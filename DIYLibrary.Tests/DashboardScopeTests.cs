using System.Text.RegularExpressions;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DIYLibrary.Tests;

public sealed class DashboardScopeTests : IClassFixture<DashboardScopeTests.ScopeFixture>
{
    private readonly ScopeFixture _fixture;

    public DashboardScopeTests(ScopeFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Member_home_shows_only_their_counts_loans_history_and_activity()
    {
        var client = Client();
        var dashboard = await OpenHomeAsync(client, SampleCatalog.AdaBarcode, $"memberId={_fixture.GraceId}");

        Assert.Contains("Hello, " + SampleCatalog.AdaName, dashboard, StringComparison.Ordinal);
        Assert.Equal(3, Stat(dashboard, "Your loans"));
        Assert.Equal(1, Stat(dashboard, "Due soon"));
        Assert.Equal(1, Stat(dashboard, "Overdue"));
        Assert.Contains("The Hobbit", dashboard, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, dashboard, StringComparison.Ordinal);
        Assert.Contains("Clean Code", dashboard, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.MakeTitle, dashboard, StringComparison.Ordinal);
        Assert.Contains(">History<", dashboard, StringComparison.Ordinal);
        Assert.Contains("Recent activity", dashboard, StringComparison.Ordinal);
        Assert.Contains("data-return-home=\"1\"", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain(SampleCatalog.PragTitle, dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain(SampleCatalog.GraceName, dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain("opened the librarian area", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain(">Members<", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain(">Books<", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain(">Reboot<", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"Librarian\"", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain("Overview", dashboard, StringComparison.Ordinal);

        var forged = await client.GetStringAsync($"/api/loans/open?memberId={_fixture.GraceId}");
        Assert.Contains("The Hobbit", forged, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, forged, StringComparison.Ordinal);
        Assert.DoesNotContain(SampleCatalog.PragTitle, forged, StringComparison.Ordinal);

        var members = await client.GetStringAsync("/Members");
        var books = await client.GetStringAsync("/Books");
        var loans = await client.GetStringAsync("/Loans");
        var reboot = await client.GetStringAsync("/Dashboard/Reboot");
        var lookup = await client.GetStringAsync($"/api/members/lookup?barcode={SampleCatalog.GraceBarcode}");
        var bookLookup = await client.GetStringAsync($"/api/books/lookup?code={SampleCatalog.PragIsbn}");

        Assert.DoesNotContain("Add member", members, StringComparison.Ordinal);
        Assert.DoesNotContain("Make librarian", members, StringComparison.Ordinal);
        Assert.DoesNotContain("Add book", books, StringComparison.Ordinal);
        Assert.DoesNotContain("Mark returned", loans, StringComparison.Ordinal);
        Assert.DoesNotContain("Restart the Raspberry Pi?", reboot, StringComparison.Ordinal);
        Assert.DoesNotContain(SampleCatalog.GraceEmail, lookup, StringComparison.Ordinal);
        Assert.DoesNotContain(SampleCatalog.PragIsbn, bookLookup, StringComparison.Ordinal);
        Assert.DoesNotContain(SampleCatalog.PragTitle, bookLookup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_member_scan_does_not_open_another_admin_page()
    {
        var client = Client();
        var gate = await client.GetStringAsync("/Members");

        Assert.Contains("Scan your librarian badge to continue.", gate, StringComparison.Ordinal);
        Assert.DoesNotContain("Scan your membership badge to open your loans.", gate, StringComparison.Ordinal);

        var stayed = await PostScanAsync(client, gate, SampleCatalog.AdaBarcode);

        Assert.Contains("Hello, " + SampleCatalog.AdaName, stayed, StringComparison.Ordinal);
        Assert.DoesNotContain("Add member", stayed, StringComparison.Ordinal);
        Assert.DoesNotContain("Make librarian", stayed, StringComparison.Ordinal);
        Assert.DoesNotContain("aria-label=\"Librarian\"", stayed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Librarian_home_still_shows_the_whole_library()
    {
        var client = Client();
        var dashboard = await OpenHomeAsync(client, SampleCatalog.LibrarianBarcode);

        Assert.Contains("Overview", dashboard, StringComparison.Ordinal);
        Assert.Contains("Recent activity", dashboard, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.GraceName, dashboard, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Librarian\"", dashboard, StringComparison.Ordinal);
        Assert.Contains(">Reboot<", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain("data-return-home=\"1\"", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain("Hello, " + SampleCatalog.GraceName, dashboard, StringComparison.Ordinal);
        Assert.Equal(2, Stat(dashboard, "Members"));
        Assert.Equal(SampleCatalog.Books.Count, Stat(dashboard, "Books"));
        Assert.Equal(4, Stat(dashboard, "Open loans"));
        Assert.Equal(1, Stat(dashboard, "Overdue"));
        Assert.Contains("The Hobbit", dashboard, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.PragTitle, dashboard, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain(">Your loans<", dashboard, StringComparison.Ordinal);
        Assert.DoesNotContain(">History<", dashboard, StringComparison.Ordinal);

        var adaLoans = await client.GetStringAsync($"/api/loans/open?memberId={_fixture.AdaId}");
        var graceLoans = await client.GetStringAsync($"/api/loans/open?memberId={_fixture.GraceId}");
        Assert.Contains("The Hobbit", adaLoans, StringComparison.Ordinal);
        Assert.DoesNotContain(SampleCatalog.PragTitle, adaLoans, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.PragTitle, graceLoans, StringComparison.Ordinal);
        Assert.DoesNotContain("The Hobbit", graceLoans, StringComparison.Ordinal);
    }

    private HttpClient Client() =>
        _fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });

    private static async Task<string> OpenHomeAsync(HttpClient client, string badge, string? query = null)
    {
        var page = await client.GetStringAsync(query is null ? "/Dashboard" : "/Dashboard?" + query);
        Assert.Contains("Scan your membership badge to open your loans.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Recent activity", page, StringComparison.Ordinal);
        return await PostScanAsync(client, page, badge);
    }

    private static async Task<string> PostScanAsync(HttpClient client, string page, string code)
    {
        var response = await client.PostAsync("/Kiosk/Scan", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = code,
            ["__RequestVerificationToken"] = Token(page)
        }));
        return await response.Content.ReadAsStringAsync();
    }

    private static int Stat(string html, string label)
    {
        var match = Regex.Match(html, $@"<div class=""text-muted"">{Regex.Escape(label)}</div><div class=""fs-2"">(\d+)</div>");
        Assert.True(match.Success, $"The {label} count was missing.");
        return int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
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

    public sealed class ScopeFixture : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("diylibrary-dashboard-").FullName;

        public ScopeFixture()
        {
            Factory = new DiyLibraryFactory(Path.Combine(_root, "library.db"));
            SeedAsync().GetAwaiter().GetResult();
        }

        public WebApplicationFactory<Program> Factory { get; }
        public long AdaId { get; private set; }
        public long GraceId { get; private set; }

        public void Dispose()
        {
            Factory.DisposeAsync().AsTask().GetAwaiter().GetResult();
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        private async Task SeedAsync()
        {
            var members = Factory.Services.GetRequiredService<IMemberRepository>();
            var books = Factory.Services.GetRequiredService<IBookRepository>();
            var loans = Factory.Services.GetRequiredService<ILoanRepository>();
            var ada = (await members.GetByBadgeAsync(SampleCatalog.AdaBarcode))!;
            var grace = (await members.GetByBadgeAsync(SampleCatalog.GraceBarcode))!;
            AdaId = ada.Id;
            GraceId = grace.Id;

            var shelf = await books.ListAsync();
            Book Find(string title) => shelf.Single(book => book.Title == title);
            var now = DateTimeOffset.UtcNow;

            await loans.CheckoutAsync(Find("The Hobbit").Id, ada.Id, now.AddDays(-20), now.AddDays(-1), "Borrowed \"The Hobbit\".", default);
            await loans.CheckoutAsync(Find(SampleCatalog.NormanTitle).Id, ada.Id, now.AddDays(-12), now.AddDays(2), $"Borrowed \"{SampleCatalog.NormanTitle}\".", default);
            await loans.CheckoutAsync(Find("Clean Code").Id, ada.Id, now.AddDays(-2), now.AddDays(10), "Borrowed \"Clean Code\".", default);
            var returned = await loans.CheckoutAsync(Find(SampleCatalog.MakeTitle).Id, ada.Id, now.AddDays(-30), now.AddDays(-16), $"Borrowed \"{SampleCatalog.MakeTitle}\".", default);
            await loans.ReturnAsync(returned, now.AddDays(-1), LibraryEventType.Return, $"Returned \"{SampleCatalog.MakeTitle}\".", default);
            await loans.CheckoutAsync(Find(SampleCatalog.PragTitle).Id, grace.Id, now.AddDays(-1), now.AddDays(10), $"Borrowed \"{SampleCatalog.PragTitle}\".", default);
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
}
