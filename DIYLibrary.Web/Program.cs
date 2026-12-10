using DIYLibrary.Web.Data;
using DIYLibrary.Web.Middleware;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;

// --add-librarian <badge> [name] flags a member as a librarian, creating the member if the badge is new.
// It is how the first librarian is set up on a fresh install, before anyone can open the admin area.
LibrarianCommand? librarianCommand = null;
if (args.Length > 0 && string.Equals(args[0], LibrarianCommand.Flag, StringComparison.Ordinal))
{
    librarianCommand = LibrarianCommand.Parse(args);
    if (librarianCommand is null)
    {
        Console.Error.WriteLine($"Usage: DIYLibrary.Web {LibrarianCommand.Flag} <badge barcode starting with M-> [\"Full Name\"]");
        Environment.ExitCode = 1;
        return;
    }

    args = [];
}

var builder = WebApplication.CreateBuilder(args);
var librarySection = builder.Configuration.GetSection(LibraryOptions.SectionName);
builder.Services.Configure<LibraryOptions>(librarySection);

builder.Services.AddControllersWithViews();
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    var timeout = librarySection.GetValue(nameof(LibraryOptions.KioskTimeoutSeconds), 30);
    options.IdleTimeout = TimeSpan.FromSeconds(Math.Max(timeout, 5));
    options.Cookie.Name = "DIYLibrary.Kiosk";
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Kiosk/Checkout";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Kiosk/Checkout";
        options.Cookie.Name = "DIYLibrary.Admin";
        options.Cookie.HttpOnly = true;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        // Signing in is tied to a member row. Deactivating the member ends the session.
        // A librarian session also ends when the librarian flag is removed. A member
        // session never gains librarian access from that check.
        options.Events.OnValidatePrincipal = LibrarianSession.ValidateAsync;
    });
builder.Services.AddAuthorization();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IDbConnectionFactory, DbConnectionFactory>();
builder.Services.AddSingleton<MigrationRunner>();
builder.Services.AddSingleton<IMemberRepository, MemberRepository>();
builder.Services.AddSingleton<IBookRepository, BookRepository>();
builder.Services.AddSingleton<ILoanRepository, LoanRepository>();
builder.Services.AddSingleton<IEventRepository, EventRepository>();
builder.Services.AddSingleton<ILoanService, LoanService>();
builder.Services.AddSingleton<IDashboardService, DashboardService>();
builder.Services.AddSingleton<IHostAddressLookup, DnsHostAddressLookup>();
builder.Services.AddHttpClient<ICoverImageService, CoverImageService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(4);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("DIYLibrary/1.0 (kiosk cover cache)");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    // CoverImageService follows redirects itself so each hop is allowlisted
    // and checked for a public address. Google Books covers may redirect to
    // books.googleusercontent.com.
    AllowAutoRedirect = false
});
builder.Services.AddHttpClient<IGoogleBooksCoverLookup, GoogleBooksCoverLookup>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(8);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("DIYLibrary/1.0 (kiosk cover cache)");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<IOpenLibraryClient, OpenLibraryClient>();
builder.Services.AddSingleton<IHostCommand, ProcessHostCommand>();
builder.Services.AddSingleton<IHostReboot, SystemdHostReboot>();
builder.Services.AddSingleton<ILibrarianAuthenticator, LibrarianAuthenticator>();
builder.Services.AddSingleton<AdminLoginThrottle>();
builder.Services.AddSingleton<DevelopmentSeeder>();
builder.Services.AddHostedService<ReminderService>();
builder.Services.AddHostedService<BackupService>();

var app = builder.Build();

var libraryOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<LibraryOptions>>().Value;
LibraryOptionsValidator.Validate(libraryOptions, app.Environment.IsProduction());

await app.Services.GetRequiredService<MigrationRunner>().ApplyAsync();
if (librarianCommand is not null)
{
    Environment.ExitCode = await librarianCommand.RunAsync(app.Services, Console.Out, Console.Error);
    return;
}

if (app.Environment.IsDevelopment())
{
    await app.Services.GetRequiredService<DevelopmentSeeder>().SeedAsync();
}

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/Kiosk/Error");
}

app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Content-Security-Policy"] = "frame-ancestors 'none'";
        headers["Referrer-Policy"] = "no-referrer";
        return Task.CompletedTask;
    });
    await next();
});

app.UseStaticFiles();
app.UseRouting();
app.UseSession();
app.UseMiddleware<LanOnlyAdminMiddleware>();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Kiosk}/{action=Index}/{id?}")
    .WithStaticAssets();
app.MapGet("/health", () => Results.Text("ok"));

app.Run();

public partial class Program
{
}
