using System.Net;
using System.Text.RegularExpressions;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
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
        Assert.Contains("Scan to visit the repository", home, StringComparison.Ordinal);
        Assert.Contains("<svg", home, StringComparison.Ordinal);
        Assert.Contains("Start", home, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, home, StringComparison.Ordinal);
        Assert.DoesNotContain(SampleCatalog.StaffTitle, home, StringComparison.Ordinal);
        Assert.Contains("/Kiosk/Cover/", home, StringComparison.Ordinal);

        var checkout = await client.GetStringAsync("/Kiosk/Checkout");
        Assert.Contains("Scan a book", checkout, StringComparison.Ordinal);
        Assert.Contains("Librarians: scan your card", checkout, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"Librarian\"", checkout, StringComparison.Ordinal);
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
    public async Task Cards_without_the_M_prefix_borrow_and_open_the_librarian_menu()
    {
        var client = Client();
        var home = await client.GetStringAsync("/Kiosk/Checkout");
        var members = _factory.Services.GetRequiredService<IMemberRepository>();
        await members.InsertAsync(new Member { Name = "Linus Torvalds", CardBarcode = "1234567", IsActive = true, CreatedAt = DateTimeOffset.UtcNow });
        await members.InsertAsync(new Member { Name = "Hedy Lamarr", CardBarcode = "LIB42", IsActive = true, IsLibrarian = true, CreatedAt = DateTimeOffset.UtcNow });

        var bag = await PostScanAsync(client, home, SampleCatalog.NormanRfid);
        Assert.Contains("Book bag", bag, StringComparison.Ordinal);

        await Task.Delay(TimeSpan.FromMilliseconds(600));
        var borrowed = await PostScanAsync(client, bag, "1234567");
        Assert.Contains("Borrowed. Due", borrowed, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, borrowed, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"Librarian\"", borrowed, StringComparison.Ordinal);

        var staff = Client();
        var start = await staff.GetStringAsync("/Kiosk/Checkout");
        var librarian = await PostScanAsync(staff, start, "lib42");
        Assert.Contains("Hello, Hedy Lamarr. Librarian tools are open.", librarian, StringComparison.Ordinal);

        var other = Client();
        var otherStart = await other.GetStringAsync("/Kiosk/Checkout");
        var oldCard = await PostScanAsync(other, otherStart, SampleCatalog.AdaBarcode);
        Assert.Contains("Hello, ", oldCard, StringComparison.Ordinal);
        Assert.DoesNotContain("Card not recognized", oldCard, StringComparison.Ordinal);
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
    public async Task Librarian_pages_send_you_to_the_scan_point()
    {
        var client = Client();
        var page = await client.GetStringAsync("/Dashboard");

        Assert.Contains("Scan your librarian card or assigned book to continue.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Recent activity", page, StringComparison.Ordinal);

        var dashboard = await PostScanAsync(client, page, SampleCatalog.LibrarianBarcode);
        Assert.Contains("Overview", dashboard, StringComparison.Ordinal);
        Assert.Contains("Recent activity", dashboard, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.GraceName, dashboard, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Librarian_card_at_the_kiosk_opens_the_menu()
    {
        var client = Client();
        var checkout = await client.GetStringAsync("/Kiosk/Checkout");

        var member = await PostScanAsync(client, checkout, SampleCatalog.AdaBarcode);
        Assert.Contains("Hello, " + SampleCatalog.AdaName, member, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"Librarian\"", member, StringComparison.Ordinal);
        Assert.DoesNotContain("Recent activity", member, StringComparison.Ordinal);

        await Task.Delay(TimeSpan.FromMilliseconds(600));
        var unknown = await PostScanAsync(client, member, "M-9999");
        Assert.Contains("Card not recognized", unknown, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"Librarian\"", unknown, StringComparison.Ordinal);

        await Task.Delay(TimeSpan.FromMilliseconds(600));
        var menu = await PostScanAsync(client, unknown, SampleCatalog.LibrarianBarcode);
        Assert.Contains("aria-label=\"Librarian\"", menu, StringComparison.Ordinal);
        Assert.Contains("Librarian tools are open.", menu, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.GraceName, menu, StringComparison.Ordinal);

        var members = await client.GetStringAsync("/Members");
        Assert.Contains("Make librarian", members, StringComparison.Ordinal);
        Assert.Contains("Remove librarian", members, StringComparison.Ordinal);

        var refused = await PostFormAsync(client, "/Members/SetLibrarian", members, new Dictionary<string, string>
        {
            ["id"] = "2",
            ["librarian"] = "false"
        });
        Assert.Contains("only active librarian", refused, StringComparison.Ordinal);

        var promoted = await PostFormAsync(client, "/Members/SetLibrarian", refused, new Dictionary<string, string>
        {
            ["id"] = "1",
            ["librarian"] = "true"
        });
        Assert.Contains("is now a librarian", promoted, StringComparison.Ordinal);

        var signedOut = await PostFormAsync(client, "/Members/SetLibrarian", promoted, new Dictionary<string, string>
        {
            ["id"] = "2",
            ["librarian"] = "false"
        });
        Assert.Contains("Librarians: scan your card", signedOut, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"Librarian\"", signedOut, StringComparison.Ordinal);
        Assert.DoesNotContain("Make librarian", signedOut, StringComparison.Ordinal);

        await Task.Delay(TimeSpan.FromMilliseconds(600));
        var ada = await PostScanAsync(client, signedOut, SampleCatalog.AdaBarcode);
        Assert.Contains("Librarian tools are open.", ada, StringComparison.Ordinal);
        Assert.Contains("Make librarian", ada, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.AdaName, ada, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task Assigned_book_opens_the_menu_and_other_scans_do_not()
    {
        var client = Client();
        var checkout = await client.GetStringAsync("/Kiosk/Checkout");
        var signedIn = await PostScanAsync(client, checkout, SampleCatalog.StaffRfid);
        Assert.Contains("aria-label=\"Librarian\"", signedIn, StringComparison.Ordinal);
        Assert.Contains("Librarian tools are open.", signedIn, StringComparison.Ordinal);
        Assert.DoesNotContain("Book bag", signedIn, StringComparison.Ordinal);

        var books = await client.GetStringAsync("/Books");
        Assert.Contains(SampleCatalog.StaffTitle, books, StringComparison.Ordinal);
        var assigned = await PostFormAsync(client, "/Books/AssignLibrarian", books, new Dictionary<string, string>
        {
            ["id"] = "1",
            ["librarianMemberId"] = "2"
        });
        Assert.Contains("signs in " + SampleCatalog.GraceName, assigned, StringComparison.Ordinal);

        await PostFormAsync(client, "/Kiosk/Logout", assigned, new Dictionary<string, string>());
        var loggedOut = await client.GetStringAsync("/Dashboard");
        Assert.Contains("Scan your librarian card or assigned book to continue.", loggedOut, StringComparison.Ordinal);
        Assert.DoesNotContain("Recent activity", loggedOut, StringComparison.Ordinal);

        var fresh = Client();
        var start = await fresh.GetStringAsync("/Kiosk/Checkout");
        var isbn = await PostScanAsync(fresh, start, SampleCatalog.NormanIsbn);
        Assert.Contains("Added " + SampleCatalog.NormanTitle, isbn, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"Librarian\"", isbn, StringComparison.Ordinal);

        await Task.Delay(TimeSpan.FromMilliseconds(600));
        var tag = await PostScanAsync(fresh, isbn, SampleCatalog.NormanRfid);
        Assert.Contains("aria-label=\"Librarian\"", tag, StringComparison.Ordinal);
        Assert.Contains("Librarian tools are open.", tag, StringComparison.Ordinal);

        var other = Client();
        var otherStart = await other.GetStringAsync("/Kiosk/Checkout");
        var bag = await PostScanAsync(other, otherStart, SampleCatalog.PragRfid);
        Assert.Contains("Book bag", bag, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.PragTitle, bag, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"Librarian\"", bag, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_cards_lock_card_scans_and_leave_book_scans_alone()
    {
        var client = Client();
        var page = await client.GetStringAsync("/Kiosk/Checkout");
        for (var i = 0; i < 5; i++)
        {
            if (i > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(600));
            }

            page = await PostScanAsync(client, page, "M-9999");
            Assert.Contains("Card not recognized", page, StringComparison.Ordinal);
            Assert.DoesNotContain("aria-label=\"Librarian\"", page, StringComparison.Ordinal);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(600));
        page = await PostScanAsync(client, page, SampleCatalog.LibrarianBarcode);
        Assert.Contains("Too many attempts", page, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"Librarian\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Hello, " + SampleCatalog.GraceName, page, StringComparison.Ordinal);

        await Task.Delay(TimeSpan.FromMilliseconds(600));
        page = await PostScanAsync(client, page, SampleCatalog.NormanRfid);
        Assert.Contains("Added " + SampleCatalog.NormanTitle, page, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"Librarian\"", page, StringComparison.Ordinal);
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

    private HttpClient Client() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });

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
