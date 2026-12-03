using System.Globalization;
using DIYLibrary.Tests.Support;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Dapper;
using Microsoft.Data.Sqlite;

namespace DIYLibrary.Tests;

public sealed class LoanServiceTests
{
    [Fact]
    public async Task Borrow_sets_due_date_and_return_clears_the_open_loan()
    {
        using var library = new TestLibrary();
        var member = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var book = await library.AddBookAsync("The Design of Everyday Things", "9780465050659", "04A1B2C3D4E5F6");

        var borrowed = await library.Loans.ToggleAsync(member.Id, book.RfidTagId!);

        Assert.True(borrowed.Succeeded);
        Assert.Equal(LoanAction.Borrowed, borrowed.Action);
        Assert.Equal(library.Clock.GetUtcNow().AddDays(14), borrowed.Loan!.DueAt);
        Assert.Equal(BookStatus.OnLoan, (await library.Books.GetByIdAsync(book.Id))!.Status);
        var open = await library.LoanRepository.GetOpenByBookIdAsync(book.Id);
        Assert.NotNull(open);
        Assert.Equal(member.Id, open.MemberId);

        var returned = await library.Loans.ToggleAsync(member.Id, "04a1b2c3d4e5f6");

        Assert.Equal(LoanAction.Returned, returned.Action);
        Assert.Equal("Returned. Thank you.", returned.Message);
        Assert.Null(await library.LoanRepository.GetOpenByBookIdAsync(book.Id));
        Assert.Equal(BookStatus.Available, (await library.Books.GetByIdAsync(book.Id))!.Status);
        Assert.NotNull((await library.LoanRepository.GetByIdAsync(open.Id))!.ReturnedAt);
    }

    [Fact]
    public async Task Isbn_scan_borrows_the_matching_copy()
    {
        using var library = new TestLibrary();
        var member = await library.AddMemberAsync("Grace Hopper", "M-1002");
        var book = await library.AddBookAsync("The Pragmatic Programmer", "978-0-13-595705-9", "04B1C2D3E4F506");

        var borrowed = await library.Loans.ToggleAsync(member.Id, "9780135957059");

        Assert.Equal(LoanAction.Borrowed, borrowed.Action);
        Assert.Equal(book.Id, borrowed.Book!.Id);
    }

    [Fact]
    public async Task Second_member_cannot_take_an_open_loan()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var grace = await library.AddMemberAsync("Grace Hopper", "M-1002");
        var book = await library.AddBookAsync("Make: Electronics", "9781680450262", "04112233445566");
        await library.Loans.ToggleAsync(ada.Id, book.RfidTagId!);

        var blocked = await library.Loans.ToggleAsync(grace.Id, book.RfidTagId!);

        Assert.False(blocked.Succeeded);
        Assert.Equal("This book is checked out to another member.", blocked.Message);
        Assert.Equal(ada.Id, (await library.LoanRepository.GetOpenByBookIdAsync(book.Id))!.MemberId);
    }

    [Fact]
    public async Task Unknown_tag_and_inactive_member_are_rejected()
    {
        using var library = new TestLibrary();
        var member = await library.AddMemberAsync("Inactive", "M-1999", active: false);
        await library.AddBookAsync("A book", "9780000000001", "04FFFFFFFFFFFF");

        var inactive = await library.Loans.ToggleAsync(member.Id, "04FFFFFFFFFFFF");
        var missing = await library.Loans.ToggleAsync(999, "04FFFFFFFFFFFF");
        var active = await library.AddMemberAsync("Active", "M-1001");
        var unknown = await library.Loans.ToggleAsync(active.Id, "04DOESNOTEXIST");

        Assert.Equal("This membership is inactive.", inactive.Message);
        Assert.Equal("Scan your membership card first.", missing.Message);
        Assert.Equal("That tag or ISBN is not in the catalog.", unknown.Message);
    }

    [Fact]
    public async Task Isbn_with_two_copies_borrows_an_available_copy_then_returns_the_members_copy()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var grace = await library.AddMemberAsync("Grace Hopper", "M-1002");
        var first = await library.AddBookAsync("Shared title", "9781111111111", "04AAAA00000001", copy: 1);
        var second = await library.AddBookAsync("Shared title", "9781111111111", "04AAAA00000002", copy: 2);

        var adaBorrow = await library.Loans.ToggleAsync(ada.Id, "9781111111111");
        var graceBorrow = await library.Loans.ToggleAsync(grace.Id, "9781111111111");
        var adaReturn = await library.Loans.ToggleAsync(ada.Id, "9781111111111");

        Assert.Equal(first.Id, adaBorrow.Book!.Id);
        Assert.Equal(second.Id, graceBorrow.Book!.Id);
        Assert.Equal(LoanAction.Returned, adaReturn.Action);
        Assert.Equal(first.Id, adaReturn.Book!.Id);
        Assert.NotNull(await library.LoanRepository.GetOpenByBookIdAsync(second.Id));
        Assert.Null(await library.LoanRepository.GetOpenByBookIdAsync(first.Id));
    }

    [Fact]
    public async Task Undo_removes_a_checkout_and_can_restore_a_return()
    {
        using var library = new TestLibrary();
        var member = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var book = await library.AddBookAsync("Undo me", null, "04UNDO00000001");
        var borrowed = await library.Loans.ToggleAsync(member.Id, book.RfidTagId!);

        var undone = await library.Loans.UndoAsync(member.Id, KioskUndoAction.Borrow, borrowed.Loan!.Id);

        Assert.True(undone.Succeeded);
        Assert.Null(await library.LoanRepository.GetByIdAsync(borrowed.Loan.Id));
        Assert.Equal(BookStatus.Available, (await library.Books.GetByIdAsync(book.Id))!.Status);

        var again = await library.Loans.ToggleAsync(member.Id, book.RfidTagId!);
        var returned = await library.Loans.ToggleAsync(member.Id, book.RfidTagId!);
        var restored = await library.Loans.UndoAsync(member.Id, KioskUndoAction.Return, returned.Loan!.Id);

        Assert.True(restored.Succeeded);
        Assert.Equal(again.Loan!.Id, (await library.LoanRepository.GetOpenByBookIdAsync(book.Id))!.Id);
    }

    [Fact]
    public async Task Checkout_bag_borrows_every_available_book_and_skips_one_already_out()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var grace = await library.AddMemberAsync("Grace Hopper", "M-1002");
        var first = await library.AddBookAsync("One", null, "04BAG000000001");
        var second = await library.AddBookAsync("Two", null, "04BAG000000002");
        var taken = await library.AddBookAsync("Taken", null, "04BAG000000003");
        await library.Loans.ToggleAsync(grace.Id, taken.RfidTagId!);

        var result = await library.Loans.CheckoutBagAsync(ada.Id, [first.Id, second.Id, taken.Id]);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Borrowed.Count);
        Assert.Contains("Borrowed 2 books.", result.Message);
        Assert.Contains("Taken is already checked out.", result.Message);
        Assert.NotNull(await library.LoanRepository.GetOpenByBookIdAsync(first.Id));
        Assert.NotNull(await library.LoanRepository.GetOpenByBookIdAsync(second.Id));

        var undone = await library.Loans.UndoManyAsync(
            ada.Id,
            KioskUndoAction.Borrow,
            result.Borrowed.Select(item => item.Loan!.Id).ToArray());
        Assert.True(undone.Succeeded);
        Assert.Null(await library.LoanRepository.GetOpenByBookIdAsync(first.Id));
        Assert.Null(await library.LoanRepository.GetOpenByBookIdAsync(second.Id));
    }

    [Fact]
    public async Task Undo_many_reports_a_partial_failure_instead_of_the_last_success()
    {
        using var library = new TestLibrary();
        var member = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var first = await library.AddBookAsync("One", null, "04PART00000001");
        var second = await library.AddBookAsync("Two", null, "04PART00000002");
        var borrowed = await library.Loans.CheckoutBagAsync(member.Id, [first.Id, second.Id]);
        var kept = borrowed.Borrowed.Single(item => item.Book!.Id == second.Id).Loan!.Id;

        var result = await library.Loans.UndoManyAsync(
            member.Id,
            KioskUndoAction.Borrow,
            [borrowed.Borrowed.Single(item => item.Book!.Id == first.Id).Loan!.Id, 999_999]);

        Assert.False(result.Succeeded);
        Assert.True(result.Partial);
        Assert.Contains("999999", result.Message, StringComparison.Ordinal);
        Assert.Null(await library.LoanRepository.GetOpenByBookIdAsync(first.Id));
        Assert.NotNull(await library.LoanRepository.GetOpenByBookIdAsync(second.Id));

        var none = await library.Loans.UndoManyAsync(member.Id, KioskUndoAction.Borrow, [999_998]);
        Assert.False(none.Succeeded);
        Assert.False(none.Partial);
        Assert.Equal(kept, (await library.LoanRepository.GetOpenByBookIdAsync(second.Id))!.Id);
    }

    [Fact]
    public async Task Staff_can_force_return_an_open_loan()
    {
        using var library = new TestLibrary();
        var member = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var book = await library.AddBookAsync("Desk copy", null, "04DESK00000001");
        var borrowed = await library.Loans.ToggleAsync(member.Id, book.RfidTagId!);

        var forced = await library.Loans.ForceReturnAsync(borrowed.Loan!.Id);

        Assert.Equal(LoanAction.Returned, forced.Action);
        Assert.Null(await library.LoanRepository.GetOpenByBookIdAsync(book.Id));
    }

    [Fact]
    public async Task Partial_unique_index_blocks_a_second_open_loan()
    {
        using var library = new TestLibrary();
        var member = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var book = await library.AddBookAsync("Only once", null, "04ONCE00000001");
        var when = library.Clock.GetUtcNow().ToString("O", CultureInfo.InvariantCulture);

        await using var connection = await library.Db.OpenAsync();
        await connection.ExecuteAsync(
            """
            INSERT INTO Loans (BookId, MemberId, CheckedOutAt, DueAt, ReturnedAt)
            VALUES (@bookId, @memberId, @when, @when, NULL)
            """,
            new { bookId = book.Id, memberId = member.Id, when });

        var duplicate = await Record.ExceptionAsync(() => connection.ExecuteAsync(
            """
            INSERT INTO Loans (BookId, MemberId, CheckedOutAt, DueAt, ReturnedAt)
            VALUES (@bookId, @memberId, @when, @when, NULL)
            """,
            new { bookId = book.Id, memberId = member.Id, when }));

        var sqlite = Assert.IsType<SqliteException>(duplicate);
        Assert.Equal(19, sqlite.SqliteErrorCode);
    }

    [Fact]
    public void Production_refuses_a_plaintext_admin_pin()
    {
        var plaintext = new LibraryOptions { Admin = new AdminOptions { Pin = "1234" } };
        var hashed = new LibraryOptions { Admin = new AdminOptions { PinHash = PinHasher.Hash("246810") } };

        Assert.Throws<InvalidOperationException>(() => LibraryOptionsValidator.Validate(plaintext, production: true));
        LibraryOptionsValidator.Validate(hashed, production: true);
        Assert.True(PinHasher.Verify("246810", hashed.Admin.PinHash));
        Assert.False(PinHasher.Verify("000000", hashed.Admin.PinHash));
        Assert.Throws<InvalidOperationException>(() =>
            LibraryOptionsValidator.Validate(new LibraryOptions { Admin = new AdminOptions { Pin = "9999" } }, production: false));
    }
}
