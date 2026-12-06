using System.Net;
using DIYLibrary.Web.Middleware;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Tests;

public sealed class LanAccessTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("192.168.0.20", true)]
    [InlineData("172.16.5.5", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("172.32.0.1", false)]
    public void Classifies_loopback_and_private_addresses(string address, bool expected)
    {
        Assert.Equal(expected, LanAddresses.IsLanOrLoopback(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("8.8.8.8", false)]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("169.254.1.1", true)]
    [InlineData("0.0.0.1", true)]
    [InlineData("100.64.0.1", true)]
    public void Blocks_non_public_cover_targets(string address, bool blocked)
    {
        Assert.Equal(blocked, LanAddresses.IsBlockedTarget(IPAddress.Parse(address)));
    }

    [Fact]
    public async Task Public_clients_cannot_open_admin()
    {
        var (context, called) = await InvokeAsync("8.8.8.8", Environments.Production, "/Dashboard");

        Assert.False(called());
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task Production_rejects_a_missing_client_address()
    {
        var (context, called) = await InvokeAsync(null, Environments.Production, "/Dashboard");

        Assert.False(called());
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task Development_allows_a_missing_client_address()
    {
        var (context, called) = await InvokeAsync(null, Environments.Development, "/Dashboard");

        Assert.True(called());
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task Public_clients_cannot_open_librarian_lookups()
    {
        var (context, called) = await InvokeAsync("8.8.8.8", Environments.Production, "/api/books/lookup");

        Assert.False(called());
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    private static async Task<(DefaultHttpContext Context, Func<bool> Called)> InvokeAsync(string? address, string environment, string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Connection.RemoteIpAddress = address is null ? null : IPAddress.Parse(address);
        context.Response.Body = new MemoryStream();
        var called = false;
        var middleware = new LanOnlyAdminMiddleware(
            _ =>
            {
                called = true;
                context.Response.StatusCode = StatusCodes.Status200OK;
                return Task.CompletedTask;
            },
            NullLogger<LanOnlyAdminMiddleware>.Instance);

        await middleware.InvokeAsync(
            context,
            Options.Create(new LibraryOptions()),
            new TestEnv(environment));
        return (context, () => called);
    }

    private sealed class TestEnv : IHostEnvironment
    {
        public TestEnv(string name) => EnvironmentName = name;
        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; } = "tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
