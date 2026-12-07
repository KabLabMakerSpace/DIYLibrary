using System.Net;
using System.Text.RegularExpressions;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace DIYLibrary.Tests;

public sealed class BookBarcodeEditTests : IAsyncDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("diylibrary-barcode-").FullName;
    private readonly DiyLibraryFactory _factory;

    public BookBarcodeEditTests()
    {
        _factory = new DiyLibraryFactory(Path.Combine(_root, "library.db"));
    }

    [Fact]
    public async Task Librarian_can_replace_a_barcode_and_scan_the_new_one()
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

        var edit = await client.GetStringAsync("/Books/Edit/1");
        Assert.Contains(SampleCatalog.NormanTitle, edit, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanIsbn, edit, StringComparison.Ordinal);

        var saved = await PostFormAsync(client, "/Books/Edit/1", edit, new Dictionary<string, string>
        {
            ["Isbn"] = "0-8044-2957-X"
        });
        Assert.Contains("Saved the barcode", saved, StringComparison.Ordinal);
        Assert.Contains("0-8044-2957-X", saved, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, saved, StringComparison.Ordinal);

        var lookup = await client.GetStringAsync("/api/books/lookup?code=9780804429573");
        Assert.Contains(SampleCatalog.NormanTitle, lookup, StringComparison.Ordinal);

        var again = await client.GetStringAsync("/Kiosk/Checkout");
        var bag = await PostFormAsync(client, "/Kiosk/Scan", again, new Dictionary<string, string>
        {
            ["code"] = "080442957x"
        });
        Assert.Contains("Added " + SampleCatalog.NormanTitle, bag, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_blank_barcode_is_rejected()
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

        var edit = await client.GetStringAsync("/Books/Edit/1");
        var rejected = await PostFormAsync(client, "/Books/Edit/1", edit, new Dictionary<string, string>
        {
            ["Isbn"] = "   "
        });

        Assert.Contains("A barcode is required", rejected, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, rejected, StringComparison.Ordinal);
        var books = await client.GetStringAsync("/Books");
        Assert.Contains(SampleCatalog.NormanIsbn, books, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_membership_badge_cannot_be_saved_as_a_book_barcode()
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

        var edit = await client.GetStringAsync("/Books/Edit/1");
        var rejected = await PostFormAsync(client, "/Books/Edit/1", edit, new Dictionary<string, string>
        {
            ["Isbn"] = "M-12"
        });

        Assert.Contains("cannot start with M-", rejected, StringComparison.Ordinal);
        var books = await client.GetStringAsync("/Books");
        Assert.Contains(SampleCatalog.NormanIsbn, books, StringComparison.Ordinal);
        Assert.DoesNotContain("M-12", books, StringComparison.Ordinal);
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

    private static async Task<string> PostFormAsync(HttpClient client, string path, string page, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = Token(page);
        var response = await client.PostAsync(path, new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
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
