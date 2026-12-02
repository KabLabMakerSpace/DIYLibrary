using System.Net;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace DIYLibrary.Tests;

public sealed class CoverImageServiceTests
{
    [Fact]
    public async Task Offline_lookup_returns_null_instead_of_throwing()
    {
        using var root = new TempContentRoot();
        var handler = new ThrowingHandler();
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
        var covers = new CoverImageService(http, root.Environment, TimeProvider.System, NullLogger<CoverImageService>.Instance);
        var book = new Book { Id = 4, Title = "Offline", CoverUrl = "https://covers.example/missing.jpg" };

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
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        jpeg = jpeg.Concat(Enumerable.Repeat((byte)1, 64)).ToArray();
        var handler = new StaticHandler(jpeg);
        using var http = new HttpClient(handler);
        var covers = new CoverImageService(http, root.Environment, TimeProvider.System, NullLogger<CoverImageService>.Instance);
        var book = new Book { Id = 9, Title = "Cached", Isbn = "9780135957059" };

        var first = await covers.TryGetAsync(book);
        var second = await covers.TryGetAsync(book);

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.Equal(1, handler.Calls);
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

    private sealed class TempContentRoot : IDisposable
    {
        private readonly string _path = Directory.CreateTempSubdirectory("diylibrary-covers-").FullName;
        public IHostEnvironment Environment { get; }

        public TempContentRoot() => Environment = new HostEnv(_path);

        public void Dispose()
        {
            try { Directory.Delete(_path, true); } catch (IOException) { }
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
