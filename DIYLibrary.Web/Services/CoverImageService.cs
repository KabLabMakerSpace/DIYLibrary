using DIYLibrary.Web.Models;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Web.Services;

public interface ICoverImageService
{
    Task<byte[]?> TryGetAsync(Book book, CancellationToken cancellationToken = default);
}

public sealed class CoverImageService : ICoverImageService
{
    private static readonly TimeSpan MissTtl = TimeSpan.FromMinutes(10);
    private readonly HttpClient _http;
    private readonly string _cacheDirectory;
    private readonly string[] _allowedHosts;
    private readonly IHostAddressLookup _addresses;
    private readonly TimeProvider _time;
    private readonly ILogger<CoverImageService> _logger;
    private readonly Dictionary<string, DateTimeOffset> _misses = new();
    private readonly object _gate = new();

    public CoverImageService(
        HttpClient http,
        IHostEnvironment environment,
        TimeProvider time,
        ILogger<CoverImageService> logger,
        IOptions<LibraryOptions> options,
        IHostAddressLookup addresses)
    {
        _http = http;
        _time = time;
        _logger = logger;
        _addresses = addresses;
        _allowedHosts = options.Value.Covers.AllowedHosts ?? [];
        _cacheDirectory = Path.Combine(environment.ContentRootPath, "data", "covers");
    }

    public async Task<byte[]?> TryGetAsync(Book book, CancellationToken cancellationToken = default)
    {
        try
        {
            var stored = TryReadStored(book.CoverUrl);
            if (stored is not null)
            {
                return stored;
            }

            var cachePath = CachePath(book);
            if (File.Exists(cachePath))
            {
                var cached = await File.ReadAllBytesAsync(cachePath, cancellationToken);
                if (IsUsableImage(cached))
                {
                    return cached;
                }
            }

            foreach (var url in CandidateUrls(book))
            {
                if (IsMiss(url))
                {
                    continue;
                }

                var downloaded = await TryDownloadAsync(url, cancellationToken);
                if (downloaded is null)
                {
                    RememberMiss(url);
                    continue;
                }

                try
                {
                    Directory.CreateDirectory(_cacheDirectory);
                    var temporary = cachePath + ".tmp";
                    await File.WriteAllBytesAsync(temporary, downloaded, cancellationToken);
                    File.Move(temporary, cachePath, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.LogInformation(ex, "Could not cache the cover for book {BookId}.", book.Id);
                }

                return downloaded;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogInformation(ex, "Cover lookup failed for book {BookId}.", book.Id);
        }

        return null;
    }

    private async Task<byte[]?> TryDownloadAsync(string url, CancellationToken cancellationToken)
    {
        if (!CoverUrlPolicy.IsAllowedHttps(url, _allowedHosts))
        {
            return null;
        }

        try
        {
            if (!await CoverUrlPolicy.ResolvesToPublicHostAsync(url, _addresses, cancellationToken))
            {
                _logger.LogInformation("Refused cover URL {Url} because the host is not a public address.", url);
                return null;
            }

            var currentUrl = url;
            for (var redirect = 0; redirect < 5; redirect++)
            {
                if (!await CoverUrlPolicy.ResolvesToPublicHostAsync(currentUrl, _addresses, cancellationToken))
                {
                    _logger.LogInformation("Refused cover URL {Url} because the host is not a public address.", currentUrl);
                    return null;
                }

                using var response = await _http.GetAsync(currentUrl, cancellationToken);
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    if (response.Headers.Location is null)
                    {
                        return null;
                    }

                    if (!Uri.TryCreate(new Uri(currentUrl), response.Headers.Location, out var redirectUri)
                        || !CoverUrlPolicy.IsAllowedHttps(redirectUri.AbsoluteUri, _allowedHosts))
                    {
                        _logger.LogInformation("Refused cover redirect to {Url}.", response.Headers.Location);
                        return null;
                    }

                    currentUrl = redirectUri.AbsoluteUri;
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                return IsUsableImage(bytes) ? bytes : null;
            }

            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            _logger.LogInformation("Cover download failed for {Url}.", url);
            return null;
        }
    }

    private IEnumerable<string> CandidateUrls(Book book)
    {
        if (CoverUrlPolicy.IsAllowedHttps(book.CoverUrl, _allowedHosts))
        {
            yield return book.CoverUrl!;
        }

        var isbn = new string((book.Isbn ?? "").Where(char.IsAsciiDigit).ToArray());
        if (isbn.Length is 10 or 13)
        {
            var openLibrary = $"https://covers.openlibrary.org/b/isbn/{isbn}-L.jpg";
            if (CoverUrlPolicy.IsAllowedHttps(openLibrary, _allowedHosts)
                && !string.Equals(book.CoverUrl, openLibrary, StringComparison.OrdinalIgnoreCase))
            {
                yield return openLibrary;
            }
        }
    }

    private string CachePath(Book book)
    {
        var isbn = new string((book.Isbn ?? "").Where(char.IsAsciiDigit).ToArray());
        var name = isbn.Length > 0 ? isbn : $"book-{book.Id}";
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '-');
        }

        return Path.Combine(_cacheDirectory, name + ".img");
    }

    private byte[]? TryReadStored(string? coverUrl)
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

        var bytes = File.ReadAllBytes(candidate);
        return IsUsableImage(bytes) ? bytes : null;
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
}
