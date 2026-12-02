using DIYLibrary.Web.Data;
using DIYLibrary.Web.Hubs;
using DIYLibrary.Web.Middleware;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;

if (args.Length == 2 && string.Equals(args[0], "--hash-pin", StringComparison.Ordinal))
{
    Console.WriteLine(PinHasher.Hash(args[1]));
    return;
}

var builder = WebApplication.CreateBuilder(args);
var librarySection = builder.Configuration.GetSection(LibraryOptions.SectionName);
builder.Services.Configure<LibraryOptions>(librarySection);

builder.Services.AddControllersWithViews();
builder.Services.AddSignalR();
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
        options.LoginPath = "/Admin/Account/Login";
        options.LogoutPath = "/Admin/Account/Logout";
        options.AccessDeniedPath = "/Admin/Account/Login";
        options.Cookie.Name = "DIYLibrary.Admin";
        options.Cookie.HttpOnly = true;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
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
builder.Services.AddHttpClient<ICoverImageService, CoverImageService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(4);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("DIYLibrary/1.0 (kiosk cover cache)");
});
builder.Services.AddSingleton<IOpenLibraryClient, OpenLibraryClient>();
builder.Services.AddSingleton<IAdminCredentialVerifier, AdminCredentialVerifier>();
builder.Services.AddSingleton<AdminLoginThrottle>();
builder.Services.AddSingleton<DevelopmentSeeder>();
builder.Services.AddHostedService<RfidReaderService>();
builder.Services.AddHostedService<ReminderService>();
builder.Services.AddHostedService<BackupService>();

var app = builder.Build();

var libraryOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<LibraryOptions>>().Value;
LibraryOptionsValidator.Validate(libraryOptions, app.Environment.IsProduction());

await app.Services.GetRequiredService<MigrationRunner>().ApplyAsync();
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

app.UseStaticFiles();
app.UseRouting();
app.UseSession();
app.UseMiddleware<LanOnlyAdminMiddleware>();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapControllerRoute(
        name: "areas",
        pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}")
    .WithStaticAssets();
app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Kiosk}/{action=Index}/{id?}")
    .WithStaticAssets();
app.MapHub<RfidHub>("/hubs/rfid");
app.MapGet("/health", () => Results.Text("ok"));

app.Run();

public partial class Program
{
}
