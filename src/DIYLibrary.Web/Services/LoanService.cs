using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Web.Services;

public interface ILoanService
{
    Task<LoanResult> ToggleAsync(long memberId, string code, CancellationToken cancellationToken = default);
    Task<LoanResult> UndoAsync(long memberId, string action, long loanId, CancellationToken cancellationToken = default);
    Task<LoanResult> ForceReturnAsync(long loanId, CancellationToken cancellationToken = default);
}

public sealed class LoanService : ILoanService
{
    private readonly LibraryOptions _options;
    private readonly TimeProvider _time;
    private readonly IMemberRepository _members;
    private readonly IBookRepository _books;
    private readonly ILoanRepository _loans;
    private readonly IEventRepository _events;
    private readonly ILogger<LoanService> _logger;

    public LoanService(
        IOptions<LibraryOptions> options,
        TimeProvider time,
        IMemberRepository members,
        IBookRepository books,
        ILoanRepository loans,
        IEventRepository events,
        ILogger<LoanService> logger)
    {
        _options = options.Value;
        _time = time;
        _members = members;
        _books = books;
        _loans = loans;
        _events = events;
        _logger = logger;
    }

    public async Task<LoanResult> ToggleAsync(long memberId, string code, CancellationToken cancellationToken = default)
    {
        var normalized = ScanCodes.Normalize(code);
        if (normalized.Length == 0 || normalized.Length > 128)
        {
            return LoanResult.Fail("That scan was empty or too long.");
        }

        var member = await _members.GetByIdAsync(memberId, cancellationToken);
        if (member is null)
        {
            return LoanResult.Fail("Scan your membership card first.");
        }

        if (!member.IsActive)
        {
            return LoanResult.Fail("This membership is inactive.");
        }

        var matches = await _books.FindAllByScanCodeAsync(normalized, cancellationToken);
        if (matches.Count == 0)
        {
            await _events.AddAsync(LibraryEventType.ScanRejected, member.Id, null, "Unknown tag or ISBN.", _time.GetUtcNow(), cancellationToken);
            return LoanResult.Fail("That tag or ISBN is not in the catalog.");
        }

        var mine = await _loans.ListOpenByMemberAsync(member.Id, cancellationToken);
        var book = ChooseCopy(matches, mine);
        if (book is null)
        {
            return LoanResult.Fail("Every copy of that ISBN is already checked out.");
        }

        var open = await _loans.GetOpenByBookIdAsync(book.Id, cancellationToken);
        if (open is null)
        {
            return await BorrowAsync(member, book, cancellationToken);
        }

        if (open.MemberId != member.Id)
        {
            await _events.AddAsync(
                LibraryEventType.ScanRejected,
                member.Id,
                book.Id,
                "Book is on loan to someone else.",
                _time.GetUtcNow(),
                cancellationToken);
            return LoanResult.Fail("This book is checked out to another member.");
        }

        return await ReturnAsync(member, book, open, cancellationToken);
    }

    public async Task<LoanResult> UndoAsync(long memberId, string action, long loanId, CancellationToken cancellationToken = default)
    {
        var member = await _members.GetByIdAsync(memberId, cancellationToken);
        if (member is null || !member.IsActive)
        {
            return LoanResult.Fail("Scan your membership card first.");
        }

        var loan = await _loans.GetByIdAsync(loanId, cancellationToken);
        if (loan is null || loan.MemberId != memberId)
        {
            return LoanResult.Fail("There is nothing to undo.");
        }

        var book = await _books.GetByIdAsync(loan.BookId, cancellationToken);
        if (book is null)
        {
            return LoanResult.Fail("There is nothing to undo.");
        }

        if (action == KioskUndoAction.Borrow)
        {
            if (loan.ReturnedAt is not null)
            {
                return LoanResult.Fail("That checkout was already returned.");
            }

            await _loans.UndoCheckoutAsync(loan, $"Undid checkout of \"{book.Title}\".", _time.GetUtcNow(), cancellationToken);
            book.Status = BookStatus.Available;
            _logger.LogInformation("Undid checkout {LoanId} for member {MemberId}.", loanId, memberId);
            return LoanResult.Ok(LoanAction.Undone, "Checkout undone. The book is back on the shelf.", book, loan);
        }

        if (action == KioskUndoAction.Return)
        {
            if (loan.ReturnedAt is null)
            {
                return LoanResult.Fail("That return was already undone.");
            }

            var conflict = await _loans.GetOpenByBookIdAsync(book.Id, cancellationToken);
            if (conflict is not null)
            {
                return LoanResult.Fail("That book was checked out again, so the return cannot be undone.");
            }

            try
            {
                await _loans.UndoReturnAsync(loan, $"Undid return of \"{book.Title}\".", _time.GetUtcNow(), cancellationToken);
            }
            catch (Exception ex) when (SqliteErrors.IsConstraint(ex))
            {
                return LoanResult.Fail("That book was checked out again, so the return cannot be undone.");
            }

            book.Status = BookStatus.OnLoan;
            loan.ReturnedAt = null;
            _logger.LogInformation("Undid return {LoanId} for member {MemberId}.", loanId, memberId);
            return LoanResult.Ok(LoanAction.Undone, "Return undone. The book is checked out again.", book, loan);
        }

        return LoanResult.Fail("There is nothing to undo.");
    }

    public async Task<LoanResult> ForceReturnAsync(long loanId, CancellationToken cancellationToken = default)
    {
        var loan = await _loans.GetByIdAsync(loanId, cancellationToken);
        if (loan is null || loan.ReturnedAt is not null)
        {
            return LoanResult.Fail("That loan is not open.");
        }

        var book = await _books.GetByIdAsync(loan.BookId, cancellationToken);
        var member = await _members.GetByIdAsync(loan.MemberId, cancellationToken);
        if (book is null || member is null)
        {
            return LoanResult.Fail("That loan is missing its book or member.");
        }

        var returnedAt = _time.GetUtcNow();
        await _loans.ReturnAsync(loan, returnedAt, LibraryEventType.StaffReturn, $"Staff return of \"{book.Title}\".", cancellationToken);
        loan.ReturnedAt = returnedAt;
        book.Status = BookStatus.Available;
        _logger.LogInformation("Staff returned loan {LoanId}.", loanId);
        return LoanResult.Ok(LoanAction.Returned, $"Returned {book.Title}.", book, loan);
    }

    private async Task<LoanResult> BorrowAsync(Member member, Book book, CancellationToken cancellationToken)
    {
        var checkedOutAt = _time.GetUtcNow();
        var dueAt = checkedOutAt.AddDays(_options.LoanDays);
        try
        {
            var loan = await _loans.CheckoutAsync(
                book.Id,
                member.Id,
                checkedOutAt,
                dueAt,
                $"Borrowed \"{book.Title}\". Due {dueAt:O}.",
                cancellationToken);
            book.Status = BookStatus.OnLoan;
            _logger.LogInformation("Member {MemberId} borrowed book {BookId} due {DueAt}.", member.Id, book.Id, dueAt);
            return LoanResult.Ok(LoanAction.Borrowed, $"Borrowed. Due {LibraryClock.DueLabel(dueAt)}.", book, loan);
        }
        catch (Exception ex) when (SqliteErrors.IsConstraint(ex))
        {
            return LoanResult.Fail("This book is checked out to another member.");
        }
    }

    private async Task<LoanResult> ReturnAsync(Member member, Book book, Loan open, CancellationToken cancellationToken)
    {
        var returnedAt = _time.GetUtcNow();
        await _loans.ReturnAsync(open, returnedAt, LibraryEventType.Return, $"Returned \"{book.Title}\".", cancellationToken);
        open.ReturnedAt = returnedAt;
        book.Status = BookStatus.Available;
        _logger.LogInformation("Member {MemberId} returned book {BookId}.", member.Id, book.Id);
        return LoanResult.Ok(LoanAction.Returned, "Returned. Thank you.", book, open);
    }

    private static Book? ChooseCopy(IReadOnlyList<Book> matches, IReadOnlyList<OpenLoanSummary> mine)
    {
        if (matches.Count == 1)
        {
            return matches[0];
        }

        var owned = matches.FirstOrDefault(book => mine.Any(loan => loan.BookId == book.Id));
        if (owned is not null)
        {
            return owned;
        }

        return matches
            .Where(book => book.Status == BookStatus.Available)
            .OrderBy(book => book.CopyNumber)
            .FirstOrDefault();
    }
}
