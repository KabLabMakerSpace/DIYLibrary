using System.Net;
using DIYLibrary.Web.Middleware;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Http;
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

    [Fact]
    public async Task Public_clients_cannot_open_admin()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/Admin/Dashboard";
        context.Connection.RemoteIpAddress = IPAddress.Parse("8.8.8.8");
        context.Response.Body = new MemoryStream();
        var called = false;
        var middleware = new LanOnlyAdminMiddleware(
            _ =>
            {
                called = true;
                return Task.CompletedTask;
            },
            NullLogger<LanOnlyAdminMiddleware>.Instance);

        await middleware.InvokeAsync(context, Options.Create(new LibraryOptions()));

        Assert.False(called);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }
}
