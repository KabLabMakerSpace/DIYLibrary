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

    public async Task InvokeAsync(HttpContext context, IOptions<LibraryOptions> options, IHostEnvironment environment)
    {
        if (!options.Value.Admin.LanOnly || !context.Request.Path.StartsWithSegments("/Admin"))
        {
            await _next(context);
            return;
        }

        var remote = context.Connection.RemoteIpAddress;
        var allowed = remote is not null
            ? LanAddresses.IsLanOrLoopback(remote)
            : !environment.IsProduction();
        if (allowed)
        {
            await _next(context);
            return;
        }

        _logger.LogWarning("Blocked admin request from {RemoteAddress}.", remote);
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsync("Admin is only available from the kiosk and the local network.");
    }
}
