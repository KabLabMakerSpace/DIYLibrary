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
    [InlineData("/Books/Lookup?code=9780465050659")]
    [InlineData("/Members/Lookup?barcode=M-1001")]
    [InlineData("/Loans/Open?memberId=1")]
    public async Task Unauthenticated_lookups_are_sent_to_the_librarian_login(string path)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Admin/Account/Login", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Removed_loan_toggle_is_not_found()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.PostAsync("/Loans/Toggle", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = SampleCatalog.NormanRfid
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
        var login = await client.GetStringAsync("/Admin/Account/Login");
        await PostFormAsync(client, "/Admin/Account/Login", login, new Dictionary<string, string>
        {
            ["CardBarcode"] = SampleCatalog.LibrarianBarcode
        });

        var lookup = await client.GetStringAsync("/Books/Lookup?code=9780465050659");

        Assert.Contains(SampleCatalog.NormanTitle, lookup, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanRfid, lookup, StringComparison.Ordinal);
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
