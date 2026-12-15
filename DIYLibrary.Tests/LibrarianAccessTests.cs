using DIYLibrary.Tests.Support;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DIYLibrary.Tests;

public sealed class LibrarianAccessTests
{
    [Fact]
    public async Task Only_an_active_member_with_the_librarian_flag_is_a_librarian()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var grace = await library.AddMemberAsync("Grace Hopper", "M-1002", librarian: true);
        var retired = await library.AddMemberAsync("Retired Librarian", "M-1003", active: false, librarian: true);
        var authenticator = new LibrarianAuthenticator(library.Members, library.Books);

        Assert.Null(await authenticator.FindLibrarianAsync(ada.CardBarcode));
        Assert.Null(await authenticator.FindLibrarianAsync(retired.CardBarcode));
        Assert.Null(await authenticator.FindLibrarianAsync("M-9999"));
        Assert.Null(await authenticator.FindLibrarianAsync("04A1B2C3D4E5F6"));
        Assert.Null(await authenticator.FindLibrarianAsync(""));

        var found = await authenticator.FindLibrarianAsync(" m-1002 ");
        Assert.NotNull(found);
        Assert.Equal(grace.Id, found.Id);
        Assert.Equal(1, await library.Members.CountActiveLibrariansAsync());
    }

    [Fact]
    public async Task An_assigned_book_tag_signs_in_that_librarian_and_an_isbn_does_not()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var grace = await library.AddMemberAsync("Grace Hopper", "M-1002", librarian: true);
        var retired = await library.AddMemberAsync("Retired Librarian", "M-1003", active: false, librarian: true);
        var token = await library.AddBookAsync("Staff shelf token", "9780000000001", "04C0FFEE000001");
        var circulating = await library.AddBookAsync("The Design of Everyday Things", "9780465050659", "04A1B2C3D4E5F6");
        var retiredBook = await library.AddBookAsync("Old token", null, "04DDEEFF001122");
        var adaBook = await library.AddBookAsync("Ada copy", null, "04ADA000000001");
        await library.Books.SetLibrarianMemberAsync(token.Id, grace.Id);
        await library.Books.SetLibrarianMemberAsync(retiredBook.Id, retired.Id);
        await library.Books.SetLibrarianMemberAsync(adaBook.Id, ada.Id);
        var authenticator = new LibrarianAuthenticator(library.Members, library.Books);

        var byTag = await authenticator.FindLibrarianByScanAsync("04c0ffee000001");
        Assert.NotNull(byTag);
        Assert.Equal(grace.Id, byTag.Id);

        Assert.Null(await authenticator.FindLibrarianByScanAsync(token.Isbn!));
        Assert.Null(await authenticator.FindLibrarianByScanAsync("978-0-00-000000-1"));
        Assert.Null(await authenticator.FindLibrarianByScanAsync(circulating.RfidTagId!));
        Assert.Null(await authenticator.FindLibrarianByScanAsync(retiredBook.RfidTagId!));
        Assert.Null(await authenticator.FindLibrarianByScanAsync(adaBook.RfidTagId!));
        Assert.Null(await authenticator.FindLibrarianAsync(token.RfidTagId!));

        await library.Members.SetLibrarianAsync(grace.Id, false);
        Assert.Null(await authenticator.FindLibrarianByScanAsync(token.RfidTagId!));
    }

    [Fact]
    public async Task The_librarian_flag_can_be_set_and_cleared()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        Assert.False((await library.Members.GetByIdAsync(ada.Id))!.IsLibrarian);

        await library.Members.SetLibrarianAsync(ada.Id, true);
        Assert.True((await library.Members.GetByIdAsync(ada.Id))!.IsLibrarian);
        Assert.Equal(1, await library.Members.CountActiveLibrariansAsync());

        await library.Members.SetLibrarianAsync(ada.Id, false);
        Assert.False((await library.Members.GetByBarcodeAsync("M-1001"))!.IsLibrarian);
        Assert.Equal(0, await library.Members.CountActiveLibrariansAsync());
    }

    [Fact]
    public async Task Command_line_creates_or_promotes_a_librarian()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada Lovelace", "M-1001", active: false);
        var services = new ServiceCollection()
            .AddSingleton<IMemberRepository>(library.Members)
            .AddSingleton<IEventRepository>(new EventRepository(library.Db))
            .AddSingleton<TimeProvider>(library.Clock)
            .BuildServiceProvider();

        Assert.Null(LibrarianCommand.Parse(["--add-librarian"]));
        Assert.Null(LibrarianCommand.Parse(["--add-librarian", "   "]));
        Assert.Null(LibrarianCommand.Parse(["--add-librarian", "two words"]));

        var promote = LibrarianCommand.Parse(["--add-librarian", "m-1001"])!;
        Assert.Equal(0, await promote.RunAsync(services, TextWriter.Null, TextWriter.Null));
        var promoted = (await library.Members.GetByIdAsync(ada.Id))!;
        Assert.True(promoted.IsLibrarian);
        Assert.True(promoted.IsActive);

        var unknown = LibrarianCommand.Parse(["--add-librarian", "M-2000"])!;
        Assert.Equal(1, await unknown.RunAsync(services, TextWriter.Null, TextWriter.Null));
        Assert.Null(await library.Members.GetByBarcodeAsync("M-2000"));

        var create = LibrarianCommand.Parse(["--add-librarian", "M-2000", "Hedy Lamarr"])!;
        Assert.Equal(0, await create.RunAsync(services, TextWriter.Null, TextWriter.Null));
        var created = (await library.Members.GetByBarcodeAsync("M-2000"))!;
        Assert.Equal("Hedy Lamarr", created.Name);
        Assert.True(created.IsLibrarian);
        Assert.Equal(2, await library.Members.CountActiveLibrariansAsync());

        var plain = LibrarianCommand.Parse(["--add-librarian", "0042", "Katherine Johnson"])!;
        Assert.Equal(0, await plain.RunAsync(services, TextWriter.Null, TextWriter.Null));
        var plainCard = (await library.Members.GetByBarcodeAsync("0042"))!;
        Assert.True(plainCard.IsLibrarian);
    }

    [Fact]
    public async Task A_card_without_the_M_prefix_signs_in_a_librarian()
    {
        using var library = new TestLibrary();
        var linus = await library.AddMemberAsync("Linus", "1234567");
        var hedy = await library.AddMemberAsync("Hedy Lamarr", "lib42", librarian: true);
        var authenticator = new LibrarianAuthenticator(library.Members, library.Books);

        var byCard = await authenticator.FindLibrarianAsync(" LIB42 ");
        Assert.NotNull(byCard);
        Assert.Equal(hedy.Id, byCard.Id);

        var byScan = await authenticator.FindLibrarianByScanAsync("lib42");
        Assert.NotNull(byScan);
        Assert.Equal(hedy.Id, byScan.Id);

        Assert.Null(await authenticator.FindLibrarianAsync(linus.CardBarcode));
        Assert.Null(await authenticator.FindLibrarianByScanAsync(linus.CardBarcode));
        Assert.Null(await authenticator.FindLibrarianByScanAsync("9999999"));
    }

    [Fact]
    public void Lockout_starts_after_five_failures_and_then_grows()
    {
        var throttle = new AdminLoginThrottle();
        var start = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 4; i++)
        {
            throttle.RecordFailure("10.0.0.8", start);
        }

        Assert.False(throttle.IsLocked("10.0.0.8", start));
        throttle.RecordFailure("10.0.0.8", start);
        Assert.Equal(TimeSpan.FromSeconds(30), throttle.RemainingLock("10.0.0.8", start));
        Assert.False(throttle.IsLocked("10.0.0.8", start.AddSeconds(30)));

        var later = start.AddSeconds(30);
        throttle.RecordFailure("10.0.0.8", later);
        Assert.Equal(TimeSpan.FromSeconds(60), throttle.RemainingLock("10.0.0.8", later));
        Assert.False(throttle.IsLocked("10.0.0.9", later));

        throttle.RecordSuccess("10.0.0.8");
        Assert.False(throttle.IsLocked("10.0.0.8", later));
    }
}
