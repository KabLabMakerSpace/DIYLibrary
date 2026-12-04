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
    public async Task Home_shows_the_catalog_and_a_start_button()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/");
        var home = await response.Content.ReadAsStringAsync();

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
        Assert.Contains("Touch To Borrow", home, StringComparison.Ordinal);
        Assert.Contains("Scan to visit the repo", home, StringComparison.Ordinal);
        Assert.Contains("<svg", home, StringComparison.Ordinal);
        Assert.Contains("Start", home, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, home, StringComparison.Ordinal);
        Assert.Contains("/Kiosk/Cover/", home, StringComparison.Ordinal);

        var checkout = await client.GetStringAsync("/Kiosk/Checkout");
        Assert.Contains("Scan a book", checkout, StringComparison.Ordinal);
        Assert.Contains("Scan to visit the repo", checkout, StringComparison.Ordinal);
        Assert.Contains("does not check that book out", home, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Home_hides_a_copy_that_is_checked_out()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });
        var checkout = await client.GetStringAsync("/Kiosk/Checkout");
        var bag = await PostScanAsync(client, checkout, SampleCatalog.NormanRfid);
        await Task.Delay(TimeSpan.FromMilliseconds(600));
        await PostScanAsync(client, bag, SampleCatalog.AdaBarcode);

        var home = await client.GetStringAsync("/");

        Assert.DoesNotContain(SampleCatalog.NormanTitle, home, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.PragTitle, home, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Member_can_borrow_and_return_from_the_kiosk()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });

        var home = await client.GetStringAsync("/Kiosk/Checkout");
        Assert.Contains("Scan a book", home, StringComparison.Ordinal);

        var one = await PostScanAsync(client, home, SampleCatalog.NormanRfid);
        Assert.Contains("Book bag", one, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, one, StringComparison.Ordinal);

        await Task.Delay(TimeSpan.FromMilliseconds(600));
        var bag = await PostScanAsync(client, one, SampleCatalog.PragRfid);
        Assert.Contains(SampleCatalog.PragTitle, bag, StringComparison.Ordinal);
        Assert.Contains("Scan your card", bag, StringComparison.Ordinal);

        await Task.Delay(TimeSpan.FromMilliseconds(600));
        var borrowed = await PostScanAsync(client, bag, SampleCatalog.AdaBarcode);
        Assert.Contains("Borrowed 2 books.", borrowed, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, borrowed, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.PragTitle, borrowed, StringComparison.Ordinal);
        Assert.Contains("Undo", borrowed, StringComparison.Ordinal);

        await Task.Delay(TimeSpan.FromMilliseconds(600));
        var returned = await PostScanAsync(client, borrowed, SampleCatalog.NormanRfid);
        Assert.Contains("Returned. Thank you.", returned, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.PragTitle, returned, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_book_and_checked_out_book_stay_out_of_the_bag()
    {
        var borrower = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });
        var home = await borrower.GetStringAsync("/Kiosk/Checkout");
        var bag = await PostScanAsync(borrower, home, SampleCatalog.MakeRfid);
        await Task.Delay(TimeSpan.FromMilliseconds(600));
        await PostScanAsync(borrower, bag, SampleCatalog.AdaBarcode);

        var other = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });
        var start = await other.GetStringAsync("/Kiosk/Checkout");
        var unknown = await PostScanAsync(other, start, "04DOESNOTEXIST");
        Assert.Contains("not in the catalog", unknown, StringComparison.Ordinal);

        await Task.Delay(TimeSpan.FromMilliseconds(600));
        var taken = await PostScanAsync(other, unknown, SampleCatalog.MakeRfid);
        Assert.Contains("already checked out", taken, StringComparison.Ordinal);
        Assert.DoesNotContain("Book bag", taken, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_card_keeps_the_bag_and_logout_clears_it()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });
        var home = await client.GetStringAsync("/Kiosk/Checkout");
        var bag = await PostScanAsync(client, home, SampleCatalog.NormanRfid);
        await Task.Delay(TimeSpan.FromMilliseconds(600));
        var rejected = await PostScanAsync(client, bag, "M-9999");
        Assert.Contains("Card not recognized", rejected, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, rejected, StringComparison.Ordinal);

        var getLogout = await client.GetAsync("/Kiosk/Logout");
        Assert.True(getLogout.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
        var stillThere = await client.GetStringAsync("/Kiosk/Checkout");
        Assert.Contains(SampleCatalog.NormanTitle, stillThere, StringComparison.Ordinal);
        await PostFormAsync(client, "/Kiosk/Logout", stillThere, new Dictionary<string, string>());
        var cleared = await client.GetStringAsync("/");
        Assert.Contains("Touch To Borrow", cleared, StringComparison.Ordinal);
        Assert.DoesNotContain("Book bag", cleared, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Remove_drops_a_book_from_the_bag()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });
        var home = await client.GetStringAsync("/Kiosk/Checkout");
        var bag = await PostScanAsync(client, home, SampleCatalog.NormanRfid);
        var bookId = Regex.Match(bag, "name=\"bookId\" value=\"(\\d+)\"").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(bookId));

        var removed = await PostFormAsync(client, "/Kiosk/Remove", bag, new Dictionary<string, string>
        {
            ["bookId"] = bookId
        });
        Assert.Contains("Removed from your book bag.", removed, StringComparison.Ordinal);
        Assert.DoesNotContain(SampleCatalog.NormanTitle, removed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_card_stays_on_the_idle_screen()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });
        var home = await client.GetStringAsync("/Kiosk/Checkout");

        var page = await PostScanAsync(client, home, "M-9999");

        Assert.Contains("Card not recognized", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Hello,", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Librarian_card_unlocks_the_admin_area()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });

        var loginResponse = await client.GetAsync("/Admin");
        var login = await loginResponse.Content.ReadAsStringAsync();
        Assert.True(loginResponse.IsSuccessStatusCode, login);
        Assert.Contains("Librarian sign-in", login, StringComparison.Ordinal);
        Assert.DoesNotContain("PIN", login, StringComparison.Ordinal);

        var member = await PostFormAsync(client, "/Admin/Account/Login", login, new Dictionary<string, string>
        {
            ["CardBarcode"] = SampleCatalog.AdaBarcode
        });
        Assert.Contains("not a librarian card", member, StringComparison.Ordinal);

        var unknown = await PostFormAsync(client, "/Admin/Account/Login", member, new Dictionary<string, string>
        {
            ["CardBarcode"] = "M-9999"
        });
        Assert.Contains("not a librarian card", unknown, StringComparison.Ordinal);

        var dashboard = await PostFormAsync(client, "/Admin/Account/Login", unknown, new Dictionary<string, string>
        {
            ["CardBarcode"] = SampleCatalog.LibrarianBarcode
        });
        Assert.Contains("Overview", dashboard, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.GraceName, dashboard, StringComparison.Ordinal);

        var members = await client.GetStringAsync("/Admin/Members");
        Assert.Contains("Make librarian", members, StringComparison.Ordinal);
        Assert.Contains("Remove librarian", members, StringComparison.Ordinal);

        // Grace is the only librarian, so she cannot remove her own flag.
        var refused = await PostFormAsync(client, "/Admin/Members/SetLibrarian", members, new Dictionary<string, string>
        {
            ["id"] = "2",
            ["librarian"] = "false"
        });
        Assert.Contains("only active librarian", refused, StringComparison.Ordinal);

        // Make Ada a librarian, then Grace removes her own flag and her session ends.
        var promoted = await PostFormAsync(client, "/Admin/Members/SetLibrarian", refused, new Dictionary<string, string>
        {
            ["id"] = "1",
            ["librarian"] = "true"
        });
        Assert.Contains("is now a librarian", promoted, StringComparison.Ordinal);

        var signedOut = await PostFormAsync(client, "/Admin/Members/SetLibrarian", promoted, new Dictionary<string, string>
        {
            ["id"] = "2",
            ["librarian"] = "false"
        });
        Assert.Contains("Librarian sign-in", signedOut, StringComparison.Ordinal);

        var ada = await PostFormAsync(client, "/Admin/Account/Login", signedOut, new Dictionary<string, string>
        {
            ["CardBarcode"] = SampleCatalog.AdaBarcode
        });
        Assert.Contains("Overview", ada, StringComparison.Ordinal);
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
