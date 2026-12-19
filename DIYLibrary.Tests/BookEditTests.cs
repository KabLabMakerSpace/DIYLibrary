using System.Text.RegularExpressions;
using DIYLibrary.Tests.Support;
using DIYLibrary.Web.Controllers;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Tests;

public sealed class BookEditTests
{
    [Fact]
    public async Task Editing_changes_the_catalog_fields_and_keeps_status_and_added_date()
    {
        using var library = new TestLibrary();
        var book = await library.AddBookAsync("Design of Things", "978-0-465-05065-9");
        var ada = await library.AddMemberAsync("Ada", "M-1001");
        await library.Loans.CheckoutBagAsync(ada.Id, [book.Id]);

        var covers = new RecordingCovers();
        var result = await Controller(library, covers).Edit(book.Id, new BookForm
        {
            Title = "  The Design of Everyday Things  ",
            Author = "Don Norman",
            Isbn = "9780465050659",
            CopyNumber = 2,
            CoverUrl = "https://books.google.com/books/content?id=abc"
        }, CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        var saved = (await library.Books.GetByIdAsync(book.Id))!;
        Assert.Equal("The Design of Everyday Things", saved.Title);
        Assert.Equal("Don Norman", saved.Author);
        Assert.Equal("9780465050659", saved.Isbn);
        Assert.Equal(2, saved.CopyNumber);
        Assert.Equal("https://books.google.com/books/content?id=abc", saved.CoverUrl);
        Assert.Equal(BookStatus.OnLoan, saved.Status);
        Assert.Equal(book.AddedAt, saved.AddedAt);

        // The ISBN and cover changed, so the old and new cached covers are dropped.
        Assert.Contains(covers.Forgotten, forgotten => forgotten.Isbn == "978-0-465-05065-9");
        Assert.Contains(covers.Forgotten, forgotten => forgotten.Isbn == "9780465050659");
    }

    [Fact]
    public async Task Changing_only_the_title_keeps_the_cached_cover()
    {
        using var library = new TestLibrary();
        var book = await library.AddBookAsync("Old title", "9780135957059");

        var covers = new RecordingCovers();
        var result = await Controller(library, covers).Edit(book.Id, new BookForm { Title = "New title", Isbn = "9780135957059", CopyNumber = 1 }, CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("New title", (await library.Books.GetByIdAsync(book.Id))!.Title);
        Assert.Empty(covers.Forgotten);
    }

    [Fact]
    public async Task Blank_optional_fields_are_saved_as_empty()
    {
        using var library = new TestLibrary();
        var book = await library.Books.InsertAsync(new Book
        {
            Title = "Make: Electronics",
            Author = "Charles Platt",
            Isbn = "9781680450262",
            CoverUrl = "https://books.google.com/x",
            AddedAt = library.Clock.GetUtcNow()
        });

        var result = await Controller(library).Edit(book.Id, new BookForm { Title = "Make: Electronics", Author = " ", Isbn = "", CoverUrl = " ", CopyNumber = 1 }, CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        var saved = (await library.Books.GetByIdAsync(book.Id))!;
        Assert.Null(saved.Author);
        Assert.Null(saved.Isbn);
        Assert.Null(saved.CoverUrl);
    }

    [Fact]
    public async Task A_cover_url_on_a_host_that_is_not_allowed_is_refused()
    {
        using var library = new TestLibrary();
        var book = await library.AddBookAsync("Book", "9780135957059");

        var controller = Controller(library);
        var result = await controller.Edit(book.Id, new BookForm { Title = "Book", Isbn = "9780135957059", CopyNumber = 1, CoverUrl = "https://evil.example/a.jpg" }, CancellationToken.None);

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey(nameof(BookForm.CoverUrl)));
        Assert.Null((await library.Books.GetByIdAsync(book.Id))!.CoverUrl);
    }

    [Fact]
    public async Task An_unchanged_stored_cover_name_can_be_saved_again()
    {
        using var library = new TestLibrary();
        var book = await library.Books.InsertAsync(new Book
        {
            Title = "Stored cover",
            CoverUrl = "stored/cover.jpg",
            AddedAt = library.Clock.GetUtcNow()
        });

        var result = await Controller(library).Edit(book.Id, new BookForm { Title = "Stored cover, 2nd ed.", CoverUrl = "stored/cover.jpg", CopyNumber = 1 }, CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        var saved = (await library.Books.GetByIdAsync(book.Id))!;
        Assert.Equal("Stored cover, 2nd ed.", saved.Title);
        Assert.Equal("stored/cover.jpg", saved.CoverUrl);
    }

    [Fact]
    public async Task An_isbn_that_matches_a_member_badge_is_refused()
    {
        using var library = new TestLibrary();
        var book = await library.AddBookAsync("Book", "9780135957059");
        await library.AddMemberAsync("Ada", "1234567");

        var controller = Controller(library);
        var result = await controller.Edit(book.Id, new BookForm { Title = "Book", Isbn = "1234567", CopyNumber = 1 }, CancellationToken.None);

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey(nameof(BookForm.Isbn)));
        Assert.Equal("9780135957059", (await library.Books.GetByIdAsync(book.Id))!.Isbn);
    }

    [Fact]
    public async Task An_unknown_book_is_not_found()
    {
        using var library = new TestLibrary();

        Assert.IsType<NotFoundResult>(await Controller(library).Edit(404, CancellationToken.None));
        Assert.IsType<NotFoundResult>(await Controller(library).Edit(404, new BookForm { Title = "Nobody", CopyNumber = 1 }, CancellationToken.None));
    }

    [Fact]
    public async Task The_edit_form_starts_with_the_saved_values()
    {
        using var library = new TestLibrary();
        var book = await library.Books.InsertAsync(new Book
        {
            Title = "The Pragmatic Programmer",
            Author = "David Thomas",
            Isbn = "9780135957059",
            CopyNumber = 3,
            CoverUrl = "https://books.google.com/p",
            AddedAt = library.Clock.GetUtcNow()
        });

        var view = Assert.IsType<ViewResult>(await Controller(library).Edit(book.Id, CancellationToken.None));
        var form = Assert.IsType<BookForm>(view.Model);
        Assert.Equal("The Pragmatic Programmer", form.Title);
        Assert.Equal("David Thomas", form.Author);
        Assert.Equal("9780135957059", form.Isbn);
        Assert.Equal(3, form.CopyNumber);
        Assert.Equal("https://books.google.com/p", form.CoverUrl);
    }

    [Fact]
    public void Editing_is_limited_to_librarians()
    {
        var authorize = typeof(BooksController)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()
            .Single();
        Assert.Equal(LibraryRoles.Librarian, authorize.Roles);
        Assert.DoesNotContain(
            typeof(BooksController).GetMethods().Where(method => method.Name == nameof(BooksController.Edit)),
            method => method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true).Length > 0);
    }

    private static BooksController Controller(TestLibrary library, ICoverImageService? covers = null) =>
        new(
            library.Books,
            library.Members,
            new EventRepository(library.Db),
            new OpenLibraryClient(NullLogger<OpenLibraryClient>.Instance),
            covers ?? new RecordingCovers(),
            Options.Create(new LibraryOptions()),
            library.Clock)
        {
            TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(
                new Microsoft.AspNetCore.Http.DefaultHttpContext(),
                new NullTempDataProvider())
        };

    private sealed class RecordingCovers : ICoverImageService
    {
        public List<Book> Forgotten { get; } = [];

        public Task<byte[]?> TryGetAsync(Book book, CancellationToken cancellationToken = default) => Task.FromResult<byte[]?>(null);

        public void Forget(Book book) => Forgotten.Add(book);
    }

    private sealed class NullTempDataProvider : Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(Microsoft.AspNetCore.Http.HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(Microsoft.AspNetCore.Http.HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}

public sealed class BookEditPageTests : IAsyncDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("diylibrary-bookedit-").FullName;
    private readonly EditFactory _factory;

    public BookEditPageTests() => _factory = new EditFactory(Path.Combine(_root, "library.db"));

    [Fact]
    public async Task A_visitor_who_has_not_scanned_a_librarian_badge_cannot_open_the_edit_page()
    {
        var client = Client();
        var bookId = await NormanIdAsync();

        var page = await client.GetStringAsync($"/Books/Edit/{bookId}");

        Assert.Contains("Scan your librarian badge to continue.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Edit book", page, StringComparison.Ordinal);

        var post = await client.PostAsync($"/Books/Edit/{bookId}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Title"] = "Hacked",
            ["CopyNumber"] = "1"
        }));
        Assert.DoesNotContain("Saved", await post.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var book = await _factory.Services.GetRequiredService<IBookRepository>().GetByIdAsync(bookId);
        Assert.Equal(SampleCatalog.NormanTitle, book!.Title);
    }

    [Fact]
    public async Task A_librarian_opens_the_edit_link_from_the_book_list_and_saves_a_change()
    {
        var client = Client();
        var bookId = await NormanIdAsync();
        var start = await client.GetStringAsync("/Kiosk/Checkout");
        var signedIn = await PostAsync(client, "/Kiosk/Scan", start, new() { ["code"] = SampleCatalog.LibrarianBarcode });
        Assert.Contains("Librarian tools are open.", signedIn, StringComparison.Ordinal);

        var list = await client.GetStringAsync("/Books");
        Assert.Contains($"/Books/Edit/{bookId}", list, StringComparison.Ordinal);

        var form = await client.GetStringAsync($"/Books/Edit/{bookId}");
        Assert.Contains("Edit book", form, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanTitle, form, StringComparison.Ordinal);
        Assert.Contains(SampleCatalog.NormanIsbn, form, StringComparison.Ordinal);

        var saved = await PostAsync(client, $"/Books/Edit/{bookId}", form, new()
        {
            ["Title"] = "The Design of Everyday Things (Revised)",
            ["Author"] = SampleCatalog.NormanAuthor,
            ["Isbn"] = SampleCatalog.NormanIsbn,
            ["CopyNumber"] = "1"
        });
        Assert.Contains("Saved The Design of Everyday Things (Revised).", saved, StringComparison.Ordinal);

        var book = (await _factory.Services.GetRequiredService<IBookRepository>().GetByIdAsync(bookId))!;
        Assert.Equal("The Design of Everyday Things (Revised)", book.Title);
    }

    private async Task<long> NormanIdAsync()
    {
        // Creating a client starts the host, which runs the migrations and the sample seeder.
        using var warm = _factory.CreateClient();
        await warm.GetAsync("/");
        var books = await _factory.Services.GetRequiredService<IBookRepository>().FindAllByScanCodeAsync(SampleCatalog.NormanIsbn);
        return books[0].Id;
    }

    private HttpClient Client() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true, HandleCookies = true });

    private static async Task<string> PostAsync(HttpClient client, string path, string page, Dictionary<string, string> fields)
    {
        var match = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        if (!match.Success)
        {
            match = Regex.Match(page, "value=\"([^\"]+)\"[^>]*name=\"__RequestVerificationToken\"");
        }

        Assert.True(match.Success, "Antiforgery token was missing from the page.");
        fields["__RequestVerificationToken"] = match.Groups[1].Value;
        var response = await client.PostAsync(path, new FormUrlEncodedContent(fields));
        return await response.Content.ReadAsStringAsync();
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

    private sealed class EditFactory : WebApplicationFactory<Program>
    {
        private readonly string _databasePath;

        public EditFactory(string databasePath) => _databasePath = databasePath;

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
