using System.Net;
using System.Text.RegularExpressions;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace DIYLibrary.Tests;

public sealed class KioskFlowTests : IAsyncDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("diylibrary-kiosk-").FullName;
    private readonly DiyLibraryFactory _factory;

    public KioskFlowTests()
    {
        _factory = new DiyLibraryFactory(Path.Combine(_root, "library.db"));
    }

    [Fact]
    public async Task Member_can_borrow_and_return_from_the_kiosk()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });

        var home = await client.GetStringAsync("/");
        Assert.Contains("Scan your card", home, StringComparison.Ordinal);

        var signedIn = await PostScanAsync(client, home, SampleCatalog.AdaBarcode);
        Assert.Contains(SampleCatalog.AdaName, signedIn, StringComparison.Ordinal);
        Assert.Contains("Hello, Ada Lovelace.", signedIn, StringComparison.Ordinal);

        var borrowed = await PostScanAsync(client, signedIn, SampleCatalog.NormanRfid);
        Assert.Contains("Borrowed.", borrowed, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, borrowed, StringComparison.Ordinal);
        Assert.Contains("Undo", borrowed, StringComparison.Ordinal);

        await Task.Delay(TimeSpan.FromMilliseconds(600));
        var returned = await PostScanAsync(client, borrowed, SampleCatalog.NormanRfid);
        Assert.Contains("Returned. Thank you.", returned, StringComparison.Ordinal);
        Assert.DoesNotContain("Due", ExtractLoans(returned), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_card_stays_on_the_idle_screen()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });
        var home = await client.GetStringAsync("/");

        var page = await PostScanAsync(client, home, "M-9999");

        Assert.Contains("Card not recognized", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Hello,", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Staff_pin_unlocks_the_admin_area()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });

        var loginResponse = await client.GetAsync("/Admin");
        var login = await loginResponse.Content.ReadAsStringAsync();
        Assert.True(loginResponse.IsSuccessStatusCode, login);
        Assert.Contains("Staff PIN", login, StringComparison.Ordinal);

        var denied = await PostFormAsync(client, "/Admin/Account/Login", login, new Dictionary<string, string>
        {
            ["Pin"] = "0000"
        });
        Assert.Contains("That PIN is not right.", denied, StringComparison.Ordinal);

        var dashboard = await PostFormAsync(client, "/Admin/Account/Login", denied, new Dictionary<string, string>
        {
            ["Pin"] = "1234"
        });
        Assert.Contains("DIYLibrary staff", dashboard, StringComparison.Ordinal);
        Assert.Contains("Overview", dashboard, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static async Task<string> PostScanAsync(HttpClient client, string page, string code)
    {
        return await PostFormAsync(client, "/Kiosk/Scan", page, new Dictionary<string, string>
        {
            ["code"] = code
        });
    }

    private static async Task<string> PostFormAsync(HttpClient client, string path, string page, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = Token(page);
        var response = await client.PostAsync(path, new FormUrlEncodedContent(fields));
        return await response.Content.ReadAsStringAsync();
    }

    private static string Token(string html)
    {
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        if (!match.Success)
        {
            match = Regex.Match(html, "value=\"([^\"]+)\"[^>]*name=\"__RequestVerificationToken\"");
        }

        Assert.True(match.Success, "Antiforgery token was missing from the page.");
        return match.Groups[1].Value;
    }

    private static string ExtractLoans(string html)
    {
        var start = html.IndexOf("Your loans", StringComparison.Ordinal);
        if (start < 0)
        {
            return "";
        }

        var end = html.IndexOf("scan-bar", start, StringComparison.Ordinal);
        return end < 0 ? html[start..] : html[start..end];
    }

    private sealed class DiyLibraryFactory : WebApplicationFactory<Program>
    {
        private readonly string _databasePath;

        public DiyLibraryFactory(string databasePath) => _databasePath = databasePath;

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting("Library:DatabasePath", _databasePath);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Library:DatabasePath"] = _databasePath
                });
            });
        }
    }
}
