using DIYLibrary.Tests.Support;
using DIYLibrary.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace DIYLibrary.Tests;

public sealed class DevelopmentSeederTests
{
    [Fact]
    public async Task Sample_books_fill_the_shelf_once()
    {
        using var library = new TestLibrary();
        var seeder = new DevelopmentSeeder(library.Members, library.Books, NullLogger<DevelopmentSeeder>.Instance);

        await seeder.SeedAsync();
        await seeder.SeedAsync();

        var books = await library.Books.ListAsync();
        Assert.Equal(SampleCatalog.Books.Count, books.Count);
        Assert.Equal(SampleCatalog.Books.Count, books.Select(book => book.Isbn).Distinct(StringComparer.Ordinal).Count());
        Assert.Contains(books, book => book.Title == SampleCatalog.NormanTitle && book.Isbn == SampleCatalog.NormanIsbn);
        Assert.Contains(books, book => book.Isbn == "9781680452464" && book.Title == "Getting Started with Raspberry Pi");
        Assert.Contains(books, book => book.Isbn == "9781419708459");
        Assert.All(books, book =>
        {
            Assert.Equal($"https://covers.openlibrary.org/b/isbn/{book.Isbn}-L.jpg", book.CoverUrl);
            Assert.StartsWith("978", book.Isbn, StringComparison.Ordinal);
            Assert.Equal(13, book.Isbn!.Length);
        });
        Assert.Equal(2, await library.Members.CountAsync());
    }

    [Fact]
    public async Task Existing_seed_rows_are_left_in_place()
    {
        using var library = new TestLibrary();
        await library.AddMemberAsync(SampleCatalog.AdaName, SampleCatalog.AdaBarcode);
        await library.AddMemberAsync(SampleCatalog.GraceName, SampleCatalog.GraceBarcode, librarian: true);
        var norman = await library.AddBookAsync(SampleCatalog.NormanTitle, "978-0-465-05065-9");
        var seeder = new DevelopmentSeeder(library.Members, library.Books, NullLogger<DevelopmentSeeder>.Instance);

        await seeder.SeedAsync();

        var books = await library.Books.ListAsync();
        Assert.Equal(SampleCatalog.Books.Count, books.Count);
        Assert.Equal(norman.Id, books.Single(book => book.Title == SampleCatalog.NormanTitle).Id);
        Assert.Equal("978-0-465-05065-9", books.Single(book => book.Title == SampleCatalog.NormanTitle).Isbn);
        Assert.Equal(1, await library.Members.CountActiveLibrariansAsync());
    }
}
