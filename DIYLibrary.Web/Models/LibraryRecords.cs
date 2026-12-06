namespace DIYLibrary.Web.Models;

public sealed class Member
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string BadgeBarcode { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsLibrarian { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class Book
{
    public long Id { get; set; }
    public string? Isbn { get; set; }
    public string Title { get; set; } = "";
    public string? Author { get; set; }
    public string? CoverUrl { get; set; }
    public int CopyNumber { get; set; } = 1;
    public string? RfidTagId { get; set; }
    public string Status { get; set; } = BookStatus.Available;
    public DateTimeOffset AddedAt { get; set; }

    /// <summary>
    /// When set, this copy's RFID tag signs that member in as a librarian.
    /// The member must still be an active librarian at scan time. The ISBN does not.
    /// </summary>
    public long? LibrarianMemberId { get; set; }
}

public sealed class Loan
{
    public long Id { get; set; }
    public long BookId { get; set; }
    public long MemberId { get; set; }
    public DateTimeOffset CheckedOutAt { get; set; }
    public DateTimeOffset DueAt { get; set; }
    public DateTimeOffset? ReturnedAt { get; set; }
}

public sealed class LibraryEvent
{
    public long Id { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string Type { get; set; } = "";
    public long? MemberId { get; set; }
    public long? BookId { get; set; }
    public string? Details { get; set; }
}

public sealed class OpenLoanSummary
{
    public long LoanId { get; set; }
    public long BookId { get; set; }
    public long MemberId { get; set; }
    public string Title { get; set; } = "";
    public string? Author { get; set; }
    public string? CoverUrl { get; set; }
    public string? Isbn { get; set; }
    public string MemberName { get; set; } = "";
    public DateTimeOffset CheckedOutAt { get; set; }
    public DateTimeOffset DueAt { get; set; }

    public bool IsOverdue(DateTimeOffset now) => DueAt < now;
}

public static class BookStatus
{
    public const string Available = "Available";
    public const string OnLoan = "OnLoan";
}

public static class LibraryEventType
{
    public const string Checkout = "Checkout";
    public const string Return = "Return";
    public const string UndoCheckout = "UndoCheckout";
    public const string UndoReturn = "UndoReturn";
    public const string MemberLogin = "MemberLogin";
    public const string KioskLogout = "KioskLogout";
    public const string ScanRejected = "ScanRejected";
    public const string MemberCreated = "MemberCreated";
    public const string BookCreated = "BookCreated";
    public const string MemberUpdated = "MemberUpdated";
    public const string LibrarianReturn = "LibrarianReturn";
    public const string LibrarianLogin = "LibrarianLogin";
    public const string LibrarianBookAssigned = "LibrarianBookAssigned";
}

public static class KioskUndoAction
{
    public const string Borrow = "borrow";
    public const string Return = "return";
}

public enum LoanAction
{
    Borrowed,
    Returned,
    Undone
}

public sealed class LoanResult
{
    public bool Succeeded { get; init; }
    public bool Partial { get; init; }
    public string Message { get; init; } = "";
    public IReadOnlyList<string> Problems { get; init; } = [];
    public LoanAction? Action { get; init; }
    public Book? Book { get; init; }
    public Loan? Loan { get; init; }

    public static LoanResult Ok(LoanAction action, string message, Book book, Loan loan) =>
        new()
        {
            Succeeded = true,
            Action = action,
            Message = message,
            Book = book,
            Loan = loan
        };

    public static LoanResult Fail(string message) => new() { Succeeded = false, Message = message };

    public static LoanResult PartialFailure(
        LoanAction action,
        string message,
        Book book,
        Loan loan,
        IReadOnlyList<string> problems) =>
        new()
        {
            Succeeded = false,
            Partial = true,
            Action = action,
            Message = message,
            Book = book,
            Loan = loan,
            Problems = problems
        };
}

public sealed class BagItem
{
    public long BookId { get; set; }
    public string Title { get; set; } = "";
    public string? Author { get; set; }
    public string? CoverUrl { get; set; }
}

public sealed class CheckoutLine
{
    public string Title { get; set; } = "";
    public string? Author { get; set; }
    public string? CoverUrl { get; set; }
    public DateTimeOffset DueAt { get; set; }
}

public sealed class KioskViewModel
{
    public Member? Member { get; set; }
    public IReadOnlyList<OpenLoanSummary> Loans { get; set; } = [];
    public IReadOnlyList<BagItem> Bag { get; set; } = [];
    public IReadOnlyList<CheckoutLine> ConfirmLines { get; set; } = [];
    public string? FlashMessage { get; set; }
    public string FlashKind { get; set; } = "info";
    public string? ConfirmAction { get; set; }
    public string? ConfirmTitle { get; set; }
    public string? ConfirmAuthor { get; set; }
    public string? ConfirmCover { get; set; }
    public DateTimeOffset? ConfirmDue { get; set; }
    public bool CanUndo { get; set; }
    public int TimeoutSeconds { get; set; } = 30;

    public bool HoldSession => Member is not null || Bag.Count > 0;
    public bool PromptForLibrarian { get; set; }
}

public sealed class BookListViewModel
{
    public IReadOnlyList<Book> Books { get; set; } = [];
    public IReadOnlyList<Member> Members { get; set; } = [];
}

public sealed class KioskHomeViewModel
{
    public IReadOnlyList<Book> Books { get; set; } = [];
    public int CatalogCount { get; set; }
}

public sealed class DashboardViewModel
{
    public int MemberCount { get; set; }
    public int BookCount { get; set; }
    public int OpenLoanCount { get; set; }
    public int OverdueCount { get; set; }
    public IReadOnlyList<LibraryEvent> RecentEvents { get; set; } = [];
}
