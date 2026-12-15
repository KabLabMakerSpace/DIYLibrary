using DIYLibrary.Tests.Support;
using DIYLibrary.Web.Controllers;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Tests;

public sealed class MemberBarcodeTests
{
    [Theory]
    [InlineData("M-1001", true)]
    [InlineData("m-7", true)]
    [InlineData("1001", false)]
    [InlineData("M-", false)]
    [InlineData("MEMBER", false)]
    public void Only_codes_with_M_and_more_count_as_prefixed(string code, bool expected)
    {
        Assert.Equal(expected, ScanCodes.HasMemberPrefix(code));
    }

    [Theory]
    [InlineData("M-1001", true)]
    [InlineData("1001", true)]
    [InlineData(" 0042 ", true)]
    [InlineData("KABLAB-77", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    [InlineData("two words", false)]
    public void Any_code_without_spaces_is_a_valid_member_card(string? code, bool expected)
    {
        Assert.Equal(expected, ScanCodes.IsValidMemberCard(code));
    }

    [Fact]
    public void A_member_card_can_be_at_most_64_characters()
    {
        Assert.True(ScanCodes.IsValidMemberCard(new string('7', 64)));
        Assert.False(ScanCodes.IsValidMemberCard(new string('7', 65)));
    }

    [Fact]
    public async Task Adding_a_member_without_M_works()
    {
        using var library = new TestLibrary();
        var controller = Members(library);

        var result = await controller.Create(new MemberForm { Name = "Linus", CardBarcode = "1234567" }, CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        var saved = await library.Members.GetByBarcodeAsync("1234567");
        Assert.NotNull(saved);
        Assert.Equal("Linus", saved.Name);
    }

    [Fact]
    public async Task A_member_card_cannot_reuse_a_book_tag_or_isbn()
    {
        using var library = new TestLibrary();
        await library.AddBookAsync("The Design of Everyday Things", "978-0-465-05065-9", "04A1B2C3D4E5F6");
        var controller = Members(library);

        var byTag = await controller.Create(new MemberForm { Name = "Tag", CardBarcode = "04a1b2c3d4e5f6" }, CancellationToken.None);
        Assert.IsType<ViewResult>(byTag);
        Assert.False(controller.ModelState.IsValid);

        var byIsbn = await Members(library).Create(new MemberForm { Name = "Isbn", CardBarcode = "9780465050659" }, CancellationToken.None);
        Assert.IsType<ViewResult>(byIsbn);

        Assert.Null(await library.Members.GetByBarcodeAsync("04A1B2C3D4E5F6"));
        Assert.Null(await library.Members.GetByBarcodeAsync("9780465050659"));
    }

    [Fact]
    public async Task A_book_cannot_reuse_a_member_card()
    {
        using var library = new TestLibrary();
        await library.AddMemberAsync("Linus", "04AAAA000001");
        await library.AddMemberAsync("Numbers", "9780465050659");

        var byTag = Books(library);
        var tagResult = await byTag.Create(new BookForm { Title = "Clash", RfidTagId = "04aaaa000001" }, CancellationToken.None);
        Assert.IsType<ViewResult>(tagResult);
        Assert.True(byTag.ModelState.ContainsKey(nameof(BookForm.RfidTagId)));

        var byIsbn = Books(library);
        var isbnResult = await byIsbn.Create(new BookForm { Title = "Clash", Isbn = "978-0-465-05065-9" }, CancellationToken.None);
        Assert.IsType<ViewResult>(isbnResult);
        Assert.True(byIsbn.ModelState.ContainsKey(nameof(BookForm.Isbn)));

        Assert.Equal(0, await library.Books.CountAsync());
    }

    private static MembersController Members(TestLibrary library) =>
        new(library.Members, library.Books, new EventRepository(library.Db), library.Clock)
        {
            TempData = new Microsoft.AspNetCore.Mvc.ViewFeatures.TempDataDictionary(
                new Microsoft.AspNetCore.Http.DefaultHttpContext(),
                new NullTempDataProvider())
        };

    private static BooksController Books(TestLibrary library) =>
        new(
            library.Books,
            library.Members,
            new EventRepository(library.Db),
            new OpenLibraryClient(NullLogger<OpenLibraryClient>.Instance),
            Options.Create(new LibraryOptions()),
            library.Clock);

    private sealed class NullTempDataProvider : Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(Microsoft.AspNetCore.Http.HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(Microsoft.AspNetCore.Http.HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
