using System.Net;
using System.Text.RegularExpressions;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace DIYLibrary.Tests;

public sealed class CatalogAuthTests : IAsyncDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("diylibrary-catalog-").FullName;
    private readonly DiyLibraryFactory _factory;

    public CatalogAuthTests()
    {
        _factory = new DiyLibraryFactory(Path.Combine(_root, "library.db"));
    }

    [Theory]
    [InlineData("/api/books/lookup?code=9780465050659")]
    [InlineData("/api/members/lookup?barcode=M-1001")]
    [InlineData("/api/loans/open?memberId=1")]
    public async Task Unauthenticated_lookups_are_sent_to_the_librarian_login(string path)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Kiosk/Checkout", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Removed_loan_toggle_is_not_found()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.PostAsync("/Loans/Toggle", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = SampleCatalog.NormanIsbn
        }));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.DoesNotContain(SampleCatalog.NormanTitle, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Librarian_can_look_up_a_book_after_signing_in()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = true,
            HandleCookies = true
        });
        var checkout = await client.GetStringAsync("/Kiosk/Checkout");
        await PostFormAsync(client, "/Kiosk/Scan", checkout, new Dictionary<string, string>
        {
            ["code"] = SampleCatalog.LibrarianBarcode
        });

        var lookup = await client.GetStringAsync("/api/books/lookup?code=9780465050659");

        Assert.Contains(SampleCatalog.NormanTitle, lookup, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanIsbn, lookup, StringComparison.Ordinal);
        Assert.DoesNotContain("Rfid", lookup, StringComparison.OrdinalIgnoreCase);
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

    private static async Task PostFormAsync(HttpClient client, string path, string page, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = Token(page);
        var response = await client.PostAsync(path, new FormUrlEncodedContent(fields));
        response.EnsureSuccessStatusCode();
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
