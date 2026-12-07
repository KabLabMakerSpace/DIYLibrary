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
        var book = await library.AddBookAsync("The Design of Everyday Things", "9780465050659");

        var borrowed = await library.Loans.ToggleAsync(member.Id, book.Isbn!);

        Assert.True(borrowed.Succeeded);
        Assert.Equal(LoanAction.Borrowed, borrowed.Action);
        Assert.Equal(library.Clock.GetUtcNow().AddDays(14), borrowed.Loan!.DueAt);
        Assert.Equal(BookStatus.OnLoan, (await library.Books.GetByIdAsync(book.Id))!.Status);
        var open = await library.LoanRepository.GetOpenByBookIdAsync(book.Id);
        Assert.NotNull(open);
        Assert.Equal(member.Id, open.MemberId);

        var returned = await library.Loans.ToggleAsync(member.Id, "978-0-465-05065-9");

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
        var book = await library.AddBookAsync("The Pragmatic Programmer", "978-0-13-595705-9");

        var borrowed = await library.Loans.ToggleAsync(member.Id, "9780135957059");

        Assert.Equal(LoanAction.Borrowed, borrowed.Action);
        Assert.Equal(book.Id, borrowed.Book!.Id);
    }

    [Fact]
    public async Task Isbn10_ending_in_x_matches_its_isbn13_without_hyphens()
    {
        using var library = new TestLibrary();
        var member = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var storedAs10 = await library.AddBookAsync("Catch-22", "0-8044-2957-X");
        var storedAs13 = await library.AddBookAsync("The Design of Everyday Things", "9780465050659");

        var borrowed = await library.Loans.ToggleAsync(member.Id, "080442957x");
        var byIsbn13 = await library.Loans.ToggleAsync(member.Id, "9780804429573");
        var byIsbn10 = await library.Loans.ToggleAsync(member.Id, "0-465-05065-4");

        Assert.Equal(LoanAction.Borrowed, borrowed.Action);
        Assert.Equal(storedAs10.Id, borrowed.Book!.Id);
        Assert.Equal(LoanAction.Returned, byIsbn13.Action);
        Assert.Equal(storedAs10.Id, byIsbn13.Book!.Id);
        Assert.Equal(LoanAction.Borrowed, byIsbn10.Action);
        Assert.Equal(storedAs13.Id, byIsbn10.Book!.Id);
    }

    [Fact]
    public async Task A_product_barcode_is_not_matched_by_isbn_hyphen_rules()
    {
        using var library = new TestLibrary();
        var member = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var book = await library.AddBookAsync("Widget", "4006381333931");

        var hyphenated = await library.Loans.ToggleAsync(member.Id, "400-6381333931");
        var exact = await library.Loans.ToggleAsync(member.Id, "4006381333931");

        Assert.Equal("That barcode is not in the catalog.", hyphenated.Message);
        Assert.Equal(LoanAction.Borrowed, exact.Action);
        Assert.Equal(book.Id, exact.Book!.Id);
    }

    [Fact]
    public async Task Second_member_cannot_take_an_open_loan()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var grace = await library.AddMemberAsync("Grace Hopper", "M-1002");
        var book = await library.AddBookAsync("Make: Electronics", "9781680450262");
        await library.Loans.ToggleAsync(ada.Id, book.Isbn!);

        var blocked = await library.Loans.ToggleAsync(grace.Id, book.Isbn!);

        Assert.False(blocked.Succeeded);
        Assert.Equal("This book is checked out to another member.", blocked.Message);
        Assert.Equal(ada.Id, (await library.LoanRepository.GetOpenByBookIdAsync(book.Id))!.MemberId);
    }

    [Fact]
    public async Task Unknown_barcode_and_inactive_member_are_rejected()
    {
        using var library = new TestLibrary();
        var member = await library.AddMemberAsync("Inactive", "M-1999", active: false);
        await library.AddBookAsync("A book", "9780000000001");

        var inactive = await library.Loans.ToggleAsync(member.Id, "9780000000001");
        var missing = await library.Loans.ToggleAsync(999, "9780000000001");
        var active = await library.AddMemberAsync("Active", "M-1001");
        var unknown = await library.Loans.ToggleAsync(active.Id, "9780000000002");

        Assert.Equal("This membership is inactive.", inactive.Message);
        Assert.Equal("Scan your membership badge first.", missing.Message);
        Assert.Equal("That barcode is not in the catalog.", unknown.Message);
    }

    [Fact]
    public async Task Isbn_with_two_copies_borrows_an_available_copy_then_returns_the_members_copy()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var grace = await library.AddMemberAsync("Grace Hopper", "M-1002");
        var first = await library.AddBookAsync("Shared title", "9781111111111", copy: 1);
        var second = await library.AddBookAsync("Shared title", "9781111111111", copy: 2);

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
        var book = await library.AddBookAsync("Undo me", "9780000000091");
        var borrowed = await library.Loans.ToggleAsync(member.Id, book.Isbn!);

        var undone = await library.Loans.UndoAsync(member.Id, KioskUndoAction.Borrow, borrowed.Loan!.Id);

        Assert.True(undone.Succeeded);
        Assert.Null(await library.LoanRepository.GetByIdAsync(borrowed.Loan.Id));
        Assert.Equal(BookStatus.Available, (await library.Books.GetByIdAsync(book.Id))!.Status);

        var again = await library.Loans.ToggleAsync(member.Id, book.Isbn!);
        var returned = await library.Loans.ToggleAsync(member.Id, book.Isbn!);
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
        var first = await library.AddBookAsync("One");
        var second = await library.AddBookAsync("Two");
        var taken = await library.AddBookAsync("Taken", "9780000000093");
        await library.Loans.ToggleAsync(grace.Id, taken.Isbn!);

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
        var first = await library.AddBookAsync("One");
        var second = await library.AddBookAsync("Two");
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
        var book = await library.AddBookAsync("Desk copy", "9780000000094");
        var borrowed = await library.Loans.ToggleAsync(member.Id, book.Isbn!);

        var forced = await library.Loans.ForceReturnAsync(borrowed.Loan!.Id);

        Assert.Equal(LoanAction.Returned, forced.Action);
        Assert.Null(await library.LoanRepository.GetOpenByBookIdAsync(book.Id));
    }

    [Fact]
    public async Task Partial_unique_index_blocks_a_second_open_loan()
    {
        using var library = new TestLibrary();
        var member = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var book = await library.AddBookAsync("Only once");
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
    public void Options_validation_no_longer_needs_an_admin_pin()
    {
        LibraryOptionsValidator.Validate(new LibraryOptions(), production: true);
        LibraryOptionsValidator.Validate(new LibraryOptions(), production: false);
        Assert.Throws<InvalidOperationException>(() =>
            LibraryOptionsValidator.Validate(new LibraryOptions { LoanDays = 0 }, production: true));
    }
}
