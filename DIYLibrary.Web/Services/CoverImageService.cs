using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using DIYLibrary.Web.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Web.Services;

public interface ICoverImageService
{
    Task<byte[]?> TryGetAsync(Book book, CancellationToken cancellationToken = default);

    /// <summary>
    /// Drops the cached cover for a book, so a changed cover URL or ISBN is fetched again.
    /// </summary>
    void Forget(Book book);
}

public sealed class CoverImageService : ICoverImageService, IDisposable
{
    private const int MaxRedirects = 3;
    private static readonly TimeSpan MissTtl = TimeSpan.FromMinutes(10);

    // Google Books answers an unknown ISBN with a PNG that says "image not available".
    // Those files pass a magic-byte check, so the kiosk would cache the stand-in
    // and never try the book page that sometimes has a real cover.
    private static readonly HashSet<string> PlaceholderSha256 = new(StringComparer.OrdinalIgnoreCase)
    {
        "12557F8948B8BDC6AF436E3A8B3ADDDD45F7F7D2B67C5832E799CDF4686F72BB",
        "3EFA8C43E5B4348F303A528C81ADF435F0111EA752FE9F0F6241478B60987FA6",
    };

    private readonly HttpClient _http;
    private readonly string _cacheDirectory;
    private readonly string[] _allowedHosts;
    private readonly IHostAddressLookup _addresses;
    private readonly IGoogleBooksCoverLookup _googleBooks;
    private readonly TimeProvider _time;
    private readonly ILogger<CoverImageService> _logger;
    private readonly Dictionary<string, DateTimeOffset> _misses = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]?>>> _inflight = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _outbound = new(3, 3);
    private readonly MemoryCache _memory = new(new MemoryCacheOptions { SizeLimit = 32 * 1024 * 1024 });

    public CoverImageService(
        HttpClient http,
        IHostEnvironment environment,
        TimeProvider time,
        ILogger<CoverImageService> logger,
        IOptions<LibraryOptions> options,
        IHostAddressLookup addresses,
        IGoogleBooksCoverLookup googleBooks)
    {
        _http = http;
        _time = time;
        _logger = logger;
        _addresses = addresses;
        _googleBooks = googleBooks;
        _allowedHosts = options.Value.Covers.AllowedHosts ?? [];
        _cacheDirectory = Path.Combine(environment.ContentRootPath, "data", "covers");
    }

    public async Task<byte[]?> TryGetAsync(Book book, CancellationToken cancellationToken = default)
    {
        try
        {
            var stored = await TryReadStoredAsync(book.CoverUrl, cancellationToken);
            if (stored is not null)
            {
                return stored;
            }

            var cachePath = CachePath(book);
            if (_memory.TryGetValue(cachePath, out byte[]? cached) && cached is not null)
            {
                return cached;
            }

            if (File.Exists(cachePath))
            {
                var fromDisk = await File.ReadAllBytesAsync(cachePath, cancellationToken);
                if (IsCoverPhoto(fromDisk))
                {
                    Remember(cachePath, fromDisk);
                    return fromDisk;
                }
            }

            if (!HasFreshCandidate(book))
            {
                return null;
            }

            var pending = _inflight.GetOrAdd(
                cachePath,
                _ => new Lazy<Task<byte[]?>>(() => DownloadAsync(book, cachePath)));
            try
            {
                return await pending.Value.WaitAsync(cancellationToken);
            }
            finally
            {
                if (pending.Value.IsCompleted)
                {
                    _inflight.TryRemove(new KeyValuePair<string, Lazy<Task<byte[]?>>>(cachePath, pending));
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogInformation(ex, "Cover lookup failed for book {BookId}.", book.Id);
        }

        return null;
    }

    public void Forget(Book book)
    {
        var cachePath = CachePath(book);
        _memory.Remove(cachePath);
        try
        {
            if (File.Exists(cachePath))
            {
                File.Delete(cachePath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogInformation(ex, "Could not remove the cached cover for book {BookId}.", book.Id);
        }

        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(book.CoverUrl))
            {
                _misses.Remove(book.CoverUrl);
            }

            if (GoogleBooksCovers.DirectIsbnCoverUrl(book.Isbn) is { } direct)
            {
                _misses.Remove(direct);
            }

            var isbn = IsbnDigits(book.Isbn);
            if (isbn.Length > 0)
            {
                _misses.Remove("isbn:" + isbn);
            }
        }
    }

    public void Dispose()
    {
        _outbound.Dispose();
        _memory.Dispose();
    }

    private bool HasFreshCandidate(Book book)
    {
        if (CoverUrlPolicy.IsAllowedHttps(book.CoverUrl, _allowedHosts) && !IsMiss(book.CoverUrl!))
        {
            return true;
        }

        var direct = GoogleBooksCovers.DirectIsbnCoverUrl(book.Isbn);
        if (direct is not null && !IsMiss(direct))
        {
            return true;
        }

        var isbn = IsbnDigits(book.Isbn);
        return isbn.Length is 10 or 13 && !IsMiss("isbn:" + isbn);
    }

    private async Task<byte[]?> DownloadAsync(Book book, string cachePath)
    {
        await _outbound.WaitAsync();
        try
        {
            if (_memory.TryGetValue(cachePath, out byte[]? cached) && cached is not null)
            {
                return cached;
            }

            if (CoverUrlPolicy.IsAllowedHttps(book.CoverUrl, _allowedHosts) && !IsMiss(book.CoverUrl!))
            {
                var saved = await TryDownloadAsync(book.CoverUrl!, CancellationToken.None);
                if (saved is not null)
                {
                    return await StoreAsync(book, cachePath, saved);
                }

                RememberMiss(book.CoverUrl!);
            }

            var direct = GoogleBooksCovers.DirectIsbnCoverUrl(book.Isbn);
            if (direct is not null && !IsMiss(direct))
            {
                var image = await TryDownloadAsync(direct, CancellationToken.None);
                if (image is not null)
                {
                    return await StoreAsync(book, cachePath, image);
                }

                RememberMiss(direct);
            }

            var isbn = IsbnDigits(book.Isbn);
            if (isbn.Length is 10 or 13 && !IsMiss("isbn:" + isbn))
            {
                var lookedUp = await _googleBooks.FindCoverUrlAsync(isbn, CancellationToken.None);
                if (string.IsNullOrWhiteSpace(lookedUp))
                {
                    RememberMiss("isbn:" + isbn);
                }
                else if (!IsMiss(lookedUp))
                {
                    var image = await TryDownloadAsync(lookedUp, CancellationToken.None);
                    if (image is not null)
                    {
                        return await StoreAsync(book, cachePath, image);
                    }

                    RememberMiss(lookedUp);
                    RememberMiss("isbn:" + isbn);
                }
            }

            return null;
        }
        finally
        {
            _outbound.Release();
        }
    }

    private async Task<byte[]?> TryDownloadAsync(string url, CancellationToken cancellationToken)
    {
        // SocketsHttpHandler does not follow redirects. Google Books cover URLs
        // can redirect to books.googleusercontent.com.
        var current = url;
        try
        {
            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                if (!CoverUrlPolicy.IsAllowedFetch(current, _allowedHosts, allowImageCdnHosts: hop > 0))
                {
                    if (hop > 0)
                    {
                        _logger.LogInformation("Refused cover redirect {Url}.", current);
                    }

                    return null;
                }

                if (!await CoverUrlPolicy.ResolvesToPublicHostAsync(current, _addresses, cancellationToken))
                {
                    _logger.LogInformation("Refused cover URL {Url} because the host is not a public address.", current);
                    return null;
                }

                using var response = await _http.GetAsync(current, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (IsRedirect(response.StatusCode))
                {
                    if (hop == MaxRedirects)
                    {
                        return null;
                    }

                    var next = ResolveRedirect(current, response.Headers.Location);
                    if (next is null)
                    {
                        return null;
                    }

                    current = next;
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                return IsCoverPhoto(bytes) ? bytes : null;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            _logger.LogInformation("Cover download failed for {Url}.", current);
            return null;
        }

        return null;
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Redirect
            or HttpStatusCode.RedirectMethod
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static string? ResolveRedirect(string currentUrl, Uri? location)
    {
        if (location is null || !Uri.TryCreate(currentUrl, UriKind.Absolute, out var current))
        {
            return null;
        }

        var next = location.IsAbsoluteUri ? location : new Uri(current, location);
        return next.IsAbsoluteUri ? next.AbsoluteUri : null;
    }

    private async Task<byte[]?> StoreAsync(Book book, string cachePath, byte[] downloaded)
    {
        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            var temporary = cachePath + ".tmp";
            await File.WriteAllBytesAsync(temporary, downloaded);
            File.Move(temporary, cachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogInformation(ex, "Could not cache the cover for book {BookId}.", book.Id);
        }

        Remember(cachePath, downloaded);
        return downloaded;
    }

    private string CachePath(Book book)
    {
        var isbn = IsbnDigits(book.Isbn);
        var name = isbn.Length > 0 ? isbn : $"book-{book.Id}";
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '-');
        }

        return Path.Combine(_cacheDirectory, name + ".cover.img");
    }

    private static string IsbnDigits(string? isbn) =>
        new((isbn ?? "").Where(char.IsAsciiDigit).ToArray());

    private async Task<byte[]?> TryReadStoredAsync(string? coverUrl, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(coverUrl) || coverUrl.Contains("://", StringComparison.Ordinal) || Path.IsPathRooted(coverUrl))
        {
            return null;
        }

        var name = coverUrl.Trim().Replace('\\', '/').TrimStart('/');
        var cacheRoot = Path.GetFullPath(_cacheDirectory);
        var candidate = Path.GetFullPath(Path.Combine(cacheRoot, name.Replace('/', Path.DirectorySeparatorChar)));
        if (!IsInside(cacheRoot, candidate) || !File.Exists(candidate))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(candidate, cancellationToken);
        return IsCoverPhoto(bytes) ? bytes : null;
    }

    private static bool IsInside(string root, string candidate)
    {
        var fullRoot = Path.GetFullPath(root);
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
        {
            fullRoot += Path.DirectorySeparatorChar;
        }

        return Path.GetFullPath(candidate).StartsWith(fullRoot, StringComparison.Ordinal);
    }

    private void Remember(string key, byte[] bytes)
    {
        if (bytes.Length >= 8 * 1024 * 1024)
        {
            return;
        }

        _memory.Set(key, bytes, new MemoryCacheEntryOptions
        {
            Size = bytes.Length,
            SlidingExpiration = TimeSpan.FromMinutes(30)
        });
    }

    private bool IsMiss(string url)
    {
        lock (_gate)
        {
            return _misses.TryGetValue(url, out var until) && until > _time.GetUtcNow();
        }
    }

    private void RememberMiss(string url)
    {
        lock (_gate)
        {
            _misses[url] = _time.GetUtcNow().Add(MissTtl);
        }
    }

    internal static bool IsUsableImage(byte[] bytes)
    {
        if (bytes.Length < 32)
        {
            return false;
        }

        var isGif = bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F';
        if (isGif && bytes.Length < 2000)
        {
            return false;
        }

        var isJpeg = bytes[0] == 0xFF && bytes[1] == 0xD8;
        var isPng = bytes[0] == 0x89 && bytes[1] == 0x50;
        var isWebp = bytes.Length > 12 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I';
        return isJpeg || isPng || isGif || isWebp;
    }

    internal static bool IsCoverPhoto(byte[] bytes)
    {
        if (!IsUsableImage(bytes))
        {
            return false;
        }

        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        if (PlaceholderSha256.Contains(hash))
        {
            return false;
        }

        // A 300x48 strip is another Google "no image" banner. Real covers are portrait.
        if (TryImageSize(bytes, out var width, out var height) && (width < 80 || height < 100))
        {
            return false;
        }

        return true;
    }

    private static bool TryImageSize(byte[] bytes, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (bytes.Length > 24 && bytes[0] == 0x89 && bytes[1] == 0x50)
        {
            width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
            height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
            return width > 0 && height > 0;
        }

        if (bytes.Length > 10 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F')
        {
            width = bytes[6] | (bytes[7] << 8);
            height = bytes[8] | (bytes[9] << 8);
            return width > 0 && height > 0;
        }

        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8)
        {
            return false;
        }

        var i = 2;
        while (i + 8 < bytes.Length)
        {
            if (bytes[i] != 0xFF)
            {
                i++;
                continue;
            }

            var marker = bytes[i + 1];
            if (marker is 0xD8 or 0xD9)
            {
                i += 2;
                continue;
            }

            if (marker == 0xDA || i + 4 > bytes.Length)
            {
                break;
            }

            var segment = (bytes[i + 2] << 8) | bytes[i + 3];
            if ((marker is 0xC0 or 0xC1 or 0xC2) && i + 9 < bytes.Length)
            {
                height = (bytes[i + 5] << 8) | bytes[i + 6];
                width = (bytes[i + 7] << 8) | bytes[i + 8];
                return width > 0 && height > 0;
            }

            if (segment < 2)
            {
                break;
            }

            i += 2 + segment;
        }

        return false;
    }
}

public static class CoverVersion
{
    /// <summary>
    /// A short token from the fields that choose a book's cover. The gallery puts it in the
    /// cover's address, so the kiosk browser's day-long image cache lets go of the old cover
    /// as soon as a librarian changes the cover URL or ISBN.
    /// </summary>
    public static string For(Book book) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{book.Isbn}\n{book.CoverUrl}")))[..8].ToLowerInvariant();
}
