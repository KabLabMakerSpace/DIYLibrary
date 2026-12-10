using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Web.Services;

public interface IGoogleBooksCoverLookup
{
    Task<string?> FindCoverUrlAsync(string isbn, CancellationToken cancellationToken = default);
}

public static partial class GoogleBooksCovers
{
    public const string ImageHost = "books.google.com";

    public static string? CoverUrlForVolume(string? volumeId)
    {
        if (string.IsNullOrWhiteSpace(volumeId)
            || volumeId.StartsWith("isbn", StringComparison.OrdinalIgnoreCase)
            || volumeId.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not '_' and not '-'))
        {
            return null;
        }

        // zoom=2 is about 300px on the long side. The kiosk card is 224px, so zoom=3
        // (often 500px and up) spends decode time the 7" panel cannot show.
        return $"https://{ImageHost}/books/content?id={volumeId}&printsec=frontcover&img=1&zoom=2&source=gbs_api";
    }

    public static string? CoverUrlFromVolumeJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var item in items.EnumerateArray())
            {
                if (item.TryGetProperty("volumeInfo", out var info)
                    && info.TryGetProperty("imageLinks", out var links))
                {
                    foreach (var name in new[] { "extraLarge", "large", "medium", "thumbnail", "small", "smallThumbnail" })
                    {
                        if (links.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                        {
                            var normalized = NormalizeImageUrl(value.GetString());
                            if (normalized is not null)
                            {
                                return normalized;
                            }
                        }
                    }
                }

                if (item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                {
                    var fromId = CoverUrlForVolume(id.GetString());
                    if (fromId is not null)
                    {
                        return fromId;
                    }
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    public static string? CoverUrlFromBookPage(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        var og = OgImage().Match(html);
        if (!og.Success)
        {
            og = OgImageReversed().Match(html);
        }

        if (og.Success)
        {
            var fromPage = NormalizeImageUrl(WebUtility.HtmlDecode(og.Groups[1].Value));
            if (fromPage is not null)
            {
                return fromPage;
            }
        }

        var id = ContentId().Match(html);
        return id.Success ? CoverUrlForVolume(id.Groups[1].Value) : null;
    }

    public static string? NormalizeImageUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        url = url.Replace("&amp;", "&", StringComparison.Ordinal).Replace("\\u0026", "&", StringComparison.Ordinal);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !string.Equals(uri.IdnHost, ImageHost, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var id = QueryValue(uri.Query, "id");
        if (string.IsNullOrEmpty(id))
        {
            var name = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            if (!string.IsNullOrEmpty(name) && !name.Contains('.', StringComparison.Ordinal))
            {
                id = name;
            }
        }

        return CoverUrlForVolume(id);
    }

    /// <summary>
    /// Front cover for an ISBN without a volumes API call or an HTML page fetch.
    /// Google returns a placeholder image when it has no art; the caller rejects that.
    /// </summary>
    public static string? DirectIsbnCoverUrl(string? isbn)
    {
        var digits = new string((isbn ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.Length is not (10 or 13))
        {
            return null;
        }

        return $"https://{ImageHost}/books/content?vid=ISBN{digits}&printsec=frontcover&img=1&zoom=2&source=gbs_api";
    }

    private static string? QueryValue(string query, string name)
    {
        var trimmed = query.TrimStart('?');
        if (trimmed.Length == 0)
        {
            return null;
        }

        foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var key = separator < 0 ? pair : pair[..separator];
            if (!string.Equals(Uri.UnescapeDataString(key), name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = separator < 0 ? "" : pair[(separator + 1)..];
            return Uri.UnescapeDataString(value);
        }

        return null;
    }

    [GeneratedRegex("property=\"og:image\"\\s+content=\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex OgImage();

    [GeneratedRegex("content=\"([^\"]+)\"\\s+property=\"og:image\"", RegexOptions.IgnoreCase)]
    private static partial Regex OgImageReversed();

    [GeneratedRegex(@"books/(?:publisher/)?content\?id=([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ContentId();
}

public sealed class GoogleBooksCoverLookup : IGoogleBooksCoverLookup
{
    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly ILogger<GoogleBooksCoverLookup> _logger;

    public GoogleBooksCoverLookup(HttpClient http, IOptions<LibraryOptions> options, ILogger<GoogleBooksCoverLookup> logger)
    {
        _http = http;
        _logger = logger;
        _apiKey = options.Value.Covers.GoogleBooksApiKey?.Trim() ?? "";
    }

    public async Task<string?> FindCoverUrlAsync(string isbn, CancellationToken cancellationToken = default)
    {
        var digits = new string((isbn ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.Length is not (10 or 13))
        {
            return null;
        }

        // Anonymous volumes calls are rejected often enough (HTTP 429) that they
        // only add a round trip. A configured key still tries the API first.
        if (_apiKey.Length > 0)
        {
            var fromApi = await TryVolumesApiAsync(digits, cancellationToken);
            if (fromApi is not null)
            {
                return fromApi;
            }
        }

        return await TryBookPageAsync(digits, cancellationToken);
    }

    private async Task<string?> TryVolumesApiAsync(string isbn, CancellationToken cancellationToken)
    {
        var url = "https://www.googleapis.com/books/v1/volumes?q="
            + Uri.EscapeDataString("isbn:" + isbn)
            + "&fields=items(id,volumeInfo/imageLinks)&maxResults=1";
        if (_apiKey.Length > 0)
        {
            url += "&key=" + Uri.EscapeDataString(_apiKey);
        }

        var json = await ReadBodyAsync(url, "www.googleapis.com", cancellationToken);
        return json is null ? null : GoogleBooksCovers.CoverUrlFromVolumeJson(json);
    }

    private async Task<string?> TryBookPageAsync(string isbn, CancellationToken cancellationToken)
    {
        // Anonymous Books API calls are often rejected. The public book page still
        // publishes the same front-cover image the API would return in og:image.
        var html = await ReadBodyAsync(
            $"https://books.google.com/books?vid=ISBN{isbn}&hl=en",
            GoogleBooksCovers.ImageHost,
            cancellationToken);
        return html is null ? null : GoogleBooksCovers.CoverUrlFromBookPage(html);
    }

    private async Task<string?> ReadBodyAsync(string url, string host, CancellationToken cancellationToken)
    {
        var current = url;
        try
        {
            for (var hop = 0; hop < 3; hop++)
            {
                if (!Uri.TryCreate(current, UriKind.Absolute, out var uri)
                    || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(uri.IdnHost, host, StringComparison.OrdinalIgnoreCase)
                    || !string.IsNullOrEmpty(uri.UserInfo))
                {
                    return null;
                }

                using var response = await _http.GetAsync(current, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or HttpStatusCode.RedirectMethod or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
                {
                    var next = response.Headers.Location;
                    if (next is null)
                    {
                        return null;
                    }

                    current = (next.IsAbsoluteUri ? next : new Uri(uri, next)).AbsoluteUri;
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Google Books cover lookup returned {StatusCode} for ISBN host {Host}.", (int)response.StatusCode, host);
                    return null;
                }

                return await response.Content.ReadAsStringAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            _logger.LogInformation("Google Books cover lookup failed for host {Host}.", host);
        }

        return null;
    }
}
