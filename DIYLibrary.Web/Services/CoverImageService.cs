using DIYLibrary.Web.Models;

namespace DIYLibrary.Web.Services;

public interface ICoverImageService
{
    Task<byte[]?> TryGetAsync(Book book, CancellationToken cancellationToken = default);
}

public sealed class CoverImageService : ICoverImageService
{
    private static readonly TimeSpan MissTtl = TimeSpan.FromMinutes(10);
    private readonly HttpClient _http;
    private readonly string _contentRoot;
    private readonly string _cacheDirectory;
    private readonly TimeProvider _time;
    private readonly ILogger<CoverImageService> _logger;
    private readonly Dictionary<string, DateTimeOffset> _misses = new();
    private readonly object _gate = new();

    public CoverImageService(HttpClient http, IHostEnvironment environment, TimeProvider time, ILogger<CoverImageService> logger)
    {
        _http = http;
        _time = time;
        _logger = logger;
        _contentRoot = environment.ContentRootPath;
        _cacheDirectory = Path.Combine(_contentRoot, "data", "covers");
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
        try
        {
            using var response = await _http.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return IsUsableImage(bytes) ? bytes : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            _logger.LogInformation("Cover download failed for {Url}.", url);
            return null;
        }
    }

    private IEnumerable<string> CandidateUrls(Book book)
    {
        if (CoverUrls.IsHttp(book.CoverUrl))
        {
            yield return book.CoverUrl!;
        }

        var isbn = new string((book.Isbn ?? "").Where(char.IsAsciiDigit).ToArray());
        if (isbn.Length is 10 or 13)
        {
            var openLibrary = $"https://covers.openlibrary.org/b/isbn/{isbn}-L.jpg";
            if (!string.Equals(book.CoverUrl, openLibrary, StringComparison.OrdinalIgnoreCase))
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
        if (string.IsNullOrWhiteSpace(coverUrl) || CoverUrls.IsHttp(coverUrl))
        {
            return null;
        }

        var relative = coverUrl.TrimStart('~', '/').Replace('/', Path.DirectorySeparatorChar);
        var rooted = Path.IsPathRooted(coverUrl)
            ? coverUrl
            : Path.Combine(_contentRoot, "wwwroot", relative);
        if (!File.Exists(rooted))
        {
            return null;
        }

        var bytes = File.ReadAllBytes(rooted);
        return IsUsableImage(bytes) ? bytes : null;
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
