using System.Net;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Tests;

public sealed class CoverImageServiceTests
{
    private static readonly IPAddress PublicAddress = IPAddress.Parse("1.1.1.1");

    [Fact]
    public async Task Offline_lookup_returns_null_instead_of_throwing()
    {
        using var root = new TempContentRoot();
        var handler = new ThrowingHandler();
        var covers = Create(root, handler, new StaticLookup(PublicAddress));
        var book = new Book
        {
            Id = 4,
            Title = "Offline",
            CoverUrl = "https://books.google.com/missing.jpg"
        };

        var bytes = await covers.TryGetAsync(book);

        Assert.Null(bytes);
        Assert.Equal(1, handler.Calls);
        var again = await covers.TryGetAsync(book);
        Assert.Null(again);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Google_books_cover_redirects_to_googleusercontent_are_followed()
    {
        using var root = new TempContentRoot();
        var jpeg = Jpeg();
        var image = "https://books.googleusercontent.com/books/content/book.jpg";
        var handler = new ScriptedHandler(uri =>
        {
            var url = uri.AbsoluteUri;
            if (url.Contains("books.google.com/books/content?id=abc", StringComparison.Ordinal))
            {
                return Redirect("https://books.googleusercontent.com/books/content/redirect");
            }

            if (url.StartsWith("https://books.googleusercontent.com/books/content/redirect", StringComparison.Ordinal))
            {
                return Redirect(image);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(jpeg)
            };
        });
        var covers = Create(root, handler, new StaticLookup(PublicAddress));
        var book = new Book
        {
            Id = 11,
            Title = "Redirected",
            CoverUrl = "https://books.google.com/books/content?id=abc&printsec=frontcover&img=1&zoom=2"
        };

        var bytes = await covers.TryGetAsync(book);

        Assert.Equal(jpeg, bytes);
        Assert.Equal(
            [
                "https://books.google.com/books/content?id=abc&printsec=frontcover&img=1&zoom=2",
                "https://books.googleusercontent.com/books/content/redirect",
                image
            ],
            handler.Urls);
    }

    [Fact]
    public async Task Cover_redirects_to_other_hosts_or_private_addresses_are_not_fetched()
    {
        using var root = new TempContentRoot();
        var handler = new ScriptedHandler(uri =>
        {
            var url = uri.AbsoluteUri;
            if (url.Contains("/evil", StringComparison.Ordinal))
            {
                return Redirect("https://evil.example/a.jpg");
            }

            if (url.Contains("/private", StringComparison.Ordinal))
            {
                return Redirect("https://ia800603.us.archive.org/secret.jpg");
            }

            if (url.Contains("/http", StringComparison.Ordinal))
            {
                return Redirect("http://archive.org/a.jpg");
            }

            return Redirect("https://archive.org.evil.com/a.jpg");
        });
        var lookup = new MappedLookup(new Dictionary<string, IPAddress[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["ia800603.us.archive.org"] = [IPAddress.Loopback]
        });
        var covers = Create(root, handler, lookup);

        await covers.TryGetAsync(new Book { Id = 1, Title = "Evil", CoverUrl = "https://books.google.com/evil" });
        await covers.TryGetAsync(new Book { Id = 2, Title = "Private", CoverUrl = "https://books.google.com/private" });
        await covers.TryGetAsync(new Book { Id = 3, Title = "Plain", CoverUrl = "https://books.google.com/http" });
        await covers.TryGetAsync(new Book { Id = 4, Title = "Lookalike", CoverUrl = "https://books.google.com/lookalike" });

        Assert.Equal(4, handler.Urls.Count);
        Assert.DoesNotContain(handler.Urls, url => url.Contains("evil.example", StringComparison.Ordinal));
        Assert.DoesNotContain(handler.Urls, url => url.Contains("ia800603", StringComparison.Ordinal));
        Assert.DoesNotContain(handler.Urls, url => url.StartsWith("http://", StringComparison.Ordinal));
        Assert.DoesNotContain(handler.Urls, url => url.Contains("archive.org.evil.com", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("https://books.googleusercontent.com/books/content/book.jpg", true)]
    [InlineData("https://lh3.googleusercontent.com/a.jpg", true)]
    [InlineData("https://books.google.com/books/content?id=abc", true)]
    [InlineData("https://archive.org/download/covers/book.jpg", false)]
    [InlineData("https://evil.example/a.jpg", false)]
    [InlineData("https://archive.org.evil.com/a.jpg", false)]
    [InlineData("http://books.google.com/a.jpg", false)]
    [InlineData("https://user@books.google.com/a.jpg", false)]
    public void Fetch_allows_google_image_cdn_only_as_a_redirect_hop(string url, bool expected)
    {
        Assert.Equal(expected, CoverUrlPolicy.IsAllowedFetch(url, ["books.google.com"], allowImageCdnHosts: true));
        if (!url.Contains("books.google.com/", StringComparison.Ordinal) || url.Contains("user@", StringComparison.Ordinal) || url.StartsWith("http://", StringComparison.Ordinal))
        {
            Assert.False(CoverUrlPolicy.IsAllowedHttps(url, ["books.google.com"]));
        }
    }

    [Fact]
    public async Task A_short_banner_is_not_cached_as_a_cover()
    {
        using var root = new TempContentRoot();
        var png = new byte[64];
        png[0] = 0x89;
        png[1] = 0x50;
        png[2] = 0x4E;
        png[3] = 0x47;
        png[16] = 0;
        png[17] = 0;
        png[18] = 1;
        png[19] = 0x2C;
        png[20] = 0;
        png[21] = 0;
        png[22] = 0;
        png[23] = 48;
        var handler = new StaticHandler(png);
        var covers = Create(root, handler, new StaticLookup(PublicAddress));

        var first = await covers.TryGetAsync(new Book
        {
            Id = 8,
            Title = "Banner",
            CoverUrl = "https://books.google.com/banner.png"
        });
        var second = await covers.TryGetAsync(new Book
        {
            Id = 8,
            Title = "Banner",
            CoverUrl = "https://books.google.com/banner.png"
        });

        Assert.Null(first);
        Assert.Null(second);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Downloaded_cover_is_cached_for_the_next_read()
    {
        using var root = new TempContentRoot();
        var jpeg = Jpeg();
        var handler = new StaticHandler(jpeg);
        var covers = Create(root, handler, new StaticLookup(PublicAddress));
        var book = new Book { Id = 9, Title = "Cached", Isbn = "9780135957059" };

        var first = await covers.TryGetAsync(book);
        var second = await covers.TryGetAsync(book);

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task A_changed_cover_url_fetches_the_new_cover_instead_of_reusing_the_old_one()
    {
        using var root = new TempContentRoot();
        var handler = new StaticHandler(Jpeg());
        var covers = Create(root, handler, new StaticLookup(PublicAddress));
        var book = new Book { Id = 9, Title = "Cached", Isbn = "9780135957059", CoverUrl = "https://books.google.com/old" };
        var edited = new Book { Id = 9, Title = "Cached", Isbn = "9780135957059", CoverUrl = "https://books.google.com/new" };
        var otherCopy = new Book { Id = 10, Title = "Cached", Isbn = "9780135957059", CoverUrl = "https://books.google.com/old" };

        Assert.NotNull(await covers.TryGetAsync(book));
        Assert.NotNull(await covers.TryGetAsync(edited));
        Assert.Equal(2, handler.Calls);

        // A copy that still has the old URL reuses the old file.
        Assert.NotNull(await covers.TryGetAsync(otherCopy));
        Assert.Equal(2, handler.Calls);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(root.Path, "data", "covers"), "*.cover.img").Length);
    }

    [Fact]
    public async Task A_book_with_no_cover_url_keeps_the_plain_isbn_cache_name()
    {
        using var root = new TempContentRoot();
        var handler = new StaticHandler(Jpeg());
        var covers = Create(root, handler, new StaticLookup(PublicAddress));

        Assert.NotNull(await covers.TryGetAsync(new Book { Id = 9, Title = "Cached", Isbn = "978-0-13-595705-9" }));

        Assert.True(File.Exists(Path.Combine(root.Path, "data", "covers", "9780135957059.cover.img")));
    }

    [Fact]
    public void Cover_version_changes_with_the_cover_url_or_isbn_only()
    {
        var book = new Book { Id = 1, Title = "A", Isbn = "9780135957059", CoverUrl = "https://books.google.com/a" };
        var retitled = new Book { Id = 1, Title = "B", Isbn = book.Isbn, CoverUrl = book.CoverUrl };
        var recovered = new Book { Id = 1, Title = "A", Isbn = book.Isbn, CoverUrl = "https://books.google.com/b" };
        var reisbn = new Book { Id = 1, Title = "A", Isbn = "9780465050659", CoverUrl = book.CoverUrl };

        Assert.Equal(CoverVersion.For(book), CoverVersion.For(retitled));
        Assert.NotEqual(CoverVersion.For(book), CoverVersion.For(recovered));
        Assert.NotEqual(CoverVersion.For(book), CoverVersion.For(reisbn));
    }

    [Fact]
    public async Task Disallowed_hosts_private_addresses_and_http_are_not_fetched()
    {
        using var root = new TempContentRoot();
        var handler = new ThrowingHandler();
        var covers = Create(root, handler, new StaticLookup(IPAddress.Loopback));

        await covers.TryGetAsync(new Book { Id = 1, Title = "Other host", CoverUrl = "https://covers.example/missing.jpg" });
        await covers.TryGetAsync(new Book { Id = 2, Title = "Plain http", CoverUrl = "http://covers.openlibrary.org/a.jpg" });
        await covers.TryGetAsync(new Book { Id = 3, Title = "Loopback", CoverUrl = "https://books.google.com/a.jpg" });

        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Local_cover_reads_stay_inside_the_cache_directory()
    {
        using var root = new TempContentRoot();
        var jpeg = Jpeg();
        var cache = Path.Combine(root.Path, "data", "covers");
        Directory.CreateDirectory(cache);
        await File.WriteAllBytesAsync(Path.Combine(cache, "shelf.img"), jpeg);
        await File.WriteAllBytesAsync(Path.Combine(root.Path, "secret.img"), jpeg);
        var handler = new ThrowingHandler();
        var covers = Create(root, handler, new StaticLookup(PublicAddress));

        var inside = await covers.TryGetAsync(new Book { Id = 1, Title = "In", CoverUrl = "shelf.img" });
        var escaped = await covers.TryGetAsync(new Book { Id = 2, Title = "Out", CoverUrl = "../../secret.img" });
        var rooted = await covers.TryGetAsync(new Book { Id = 3, Title = "Root", CoverUrl = "/etc/passwd" });

        Assert.Equal(jpeg, inside);
        Assert.Null(escaped);
        Assert.Null(rooted);
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("https://covers.openlibrary.org/b/isbn/1-L.jpg", true)]
    [InlineData("http://covers.openlibrary.org/b/isbn/1-L.jpg", false)]
    [InlineData("https://user@covers.openlibrary.org/a.jpg", false)]
    [InlineData("https://evil.example/a.jpg", false)]
    [InlineData("https://127.0.0.1/a.jpg", false)]
    [InlineData("  ", true)]
    public void Save_accepts_only_blank_or_allow_listed_https_urls(string url, bool expected)
    {
        Assert.Equal(expected, CoverUrlPolicy.IsAcceptableForSave(url, ["covers.openlibrary.org"]));
    }

    private static CoverImageService Create(TempContentRoot root, HttpMessageHandler handler, IHostAddressLookup lookup)
    {
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
        return new CoverImageService(
            http,
            root.Environment,
            TimeProvider.System,
            NullLogger<CoverImageService>.Instance,
            Options.Create(new LibraryOptions()),
            lookup,
            new NullGoogleBooks());
    }

    private static byte[] Jpeg()
    {
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        return jpeg.Concat(Enumerable.Repeat((byte)1, 64)).ToArray();
    }

    private sealed class NullGoogleBooks : IGoogleBooksCoverLookup
    {
        public Task<string?> FindCoverUrlAsync(string isbn, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            throw new HttpRequestException("offline");
        }
    }

    private static HttpResponseMessage Redirect(string location) =>
            new(HttpStatusCode.Found)
            {
                Headers = { Location = new Uri(location) }
            };

        private sealed class ScriptedHandler : HttpMessageHandler
        {
            private readonly Func<Uri, HttpResponseMessage> _next;
            public List<string> Urls { get; } = [];

            public ScriptedHandler(Func<Uri, HttpResponseMessage> next) => _next = next;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Urls.Add(request.RequestUri!.AbsoluteUri);
                return Task.FromResult(_next(request.RequestUri!));
            }
        }

        private sealed class StaticHandler : HttpMessageHandler
    {
        private readonly byte[] _bytes;
        public int Calls { get; private set; }

        public StaticHandler(byte[] bytes) => _bytes = bytes;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(_bytes)
            });
        }
    }

    private sealed class MappedLookup : IHostAddressLookup
        {
            private readonly Dictionary<string, IPAddress[]> _hosts;

            public MappedLookup(Dictionary<string, IPAddress[]> hosts) => _hosts = hosts;

            public Task<IReadOnlyList<IPAddress>> LookupAsync(string host, CancellationToken cancellationToken)
            {
                if (_hosts.TryGetValue(host, out var addresses))
                {
                    return Task.FromResult<IReadOnlyList<IPAddress>>(addresses);
                }

                return Task.FromResult<IReadOnlyList<IPAddress>>([IPAddress.Parse("1.1.1.1")]);
            }
        }

        private sealed class StaticLookup : IHostAddressLookup
    {
        private readonly IPAddress[] _addresses;

        public StaticLookup(params IPAddress[] addresses) => _addresses = addresses;

        public Task<IReadOnlyList<IPAddress>> LookupAsync(string host, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<IPAddress>>(_addresses);
    }

    private sealed class TempContentRoot : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("diylibrary-covers-").FullName;
        public IHostEnvironment Environment { get; }

        public TempContentRoot() => Environment = new HostEnv(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, true); } catch (IOException) { }
        }

        private sealed class HostEnv : IHostEnvironment
        {
            public HostEnv(string path) => ContentRootPath = path;
            public string EnvironmentName { get; set; } = "Development";
            public string ApplicationName { get; set; } = "tests";
            public string ContentRootPath { get; set; }
            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }
    }
}
