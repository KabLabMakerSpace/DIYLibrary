using DIYLibrary.Web.Services;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Web.Middleware;

public sealed class LanOnlyAdminMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<LanOnlyAdminMiddleware> _logger;

    public LanOnlyAdminMiddleware(RequestDelegate next, ILogger<LanOnlyAdminMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, IOptions<LibraryOptions> options)
    {
        var remote = context.Connection.RemoteIpAddress;
        // A missing peer address means an in-process or local socket connection.
        // TCP clients always present an address, and public ones are rejected.
        var allowed = remote is null || LanAddresses.IsLanOrLoopback(remote);
        if (options.Value.Admin.LanOnly
            && context.Request.Path.StartsWithSegments("/Admin")
            && !allowed)
        {
            _logger.LogWarning("Blocked admin request from {RemoteAddress}.", remote);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsync("Admin is only available from the kiosk and the local network.");
            return;
        }

        await _next(context);
    }
}
