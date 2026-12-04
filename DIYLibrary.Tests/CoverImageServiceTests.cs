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
            CoverUrl = "https://covers.openlibrary.org/missing.jpg"
        };

        var bytes = await covers.TryGetAsync(book);

        Assert.Null(bytes);
        Assert.Equal(1, handler.Calls);
        var again = await covers.TryGetAsync(book);
        Assert.Null(again);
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
    public async Task Disallowed_hosts_private_addresses_and_http_are_not_fetched()
    {
        using var root = new TempContentRoot();
        var handler = new ThrowingHandler();
        var covers = Create(root, handler, new StaticLookup(IPAddress.Loopback));

        await covers.TryGetAsync(new Book { Id = 1, Title = "Other host", CoverUrl = "https://covers.example/missing.jpg" });
        await covers.TryGetAsync(new Book { Id = 2, Title = "Plain http", CoverUrl = "http://covers.openlibrary.org/a.jpg" });
        await covers.TryGetAsync(new Book { Id = 3, Title = "Loopback", CoverUrl = "https://covers.openlibrary.org/a.jpg" });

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
            lookup);
    }

    private static byte[] Jpeg()
    {
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        return jpeg.Concat(Enumerable.Repeat((byte)1, 64)).ToArray();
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
