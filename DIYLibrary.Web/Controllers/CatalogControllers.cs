using System.Globalization;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace DIYLibrary.Web.Controllers;

public sealed class BooksController : Controller
{
    private readonly IBookRepository _books;
    private readonly IOpenLibraryClient _openLibrary;

    public BooksController(IBookRepository books, IOpenLibraryClient openLibrary)
    {
        _books = books;
        _openLibrary = openLibrary;
    }

    [HttpGet]
    public async Task<IActionResult> Lookup(string? code, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return BadRequest(new { message = "A tag or ISBN is required." });
        }

        var matches = await _books.FindAllByScanCodeAsync(code, cancellationToken);
        if (matches.Count == 0)
        {
            return NotFound(new { message = "Book not found." });
        }

        return Json(matches.Select(book => new
        {
            book.Id,
            book.Title,
            book.Author,
            book.Isbn,
            book.CopyNumber,
            book.Status,
            book.RfidTagId,
            book.CoverUrl
        }));
    }

    [HttpPost]
    public async Task<IActionResult> Import(string? isbn, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(isbn))
        {
            return BadRequest(new { message = "An ISBN is required." });
        }

        var imported = await _openLibrary.LookupIsbnAsync(isbn.Trim(), cancellationToken);
        if (imported is null)
        {
            return StatusCode(StatusCodes.Status501NotImplemented, new
            {
                message = "Open Library import is not implemented yet. Add the book by hand in the admin area."
            });
        }

        return Json(imported);
    }
}

public sealed class MembersController : Controller
{
    private readonly IMemberRepository _members;

    public MembersController(IMemberRepository members) => _members = members;

    [HttpGet]
    public async Task<IActionResult> Lookup(string? barcode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return BadRequest(new { message = "A card barcode is required." });
        }

        var member = await _members.GetByBarcodeAsync(barcode, cancellationToken);
        if (member is null)
        {
            return NotFound(new { message = "Member not found." });
        }

        return Json(new { member.Id, member.Name, member.IsActive });
    }
}

public sealed class LoansController : Controller
{
    private readonly ILoanRepository _loans;
    private readonly ILoanService _loanService;

    public LoansController(ILoanRepository loans, ILoanService loanService)
    {
        _loans = loans;
        _loanService = loanService;
    }

    [HttpGet]
    public async Task<IActionResult> Open(long memberId, CancellationToken cancellationToken)
    {
        if (!CanSee(memberId))
        {
            return Unauthorized();
        }

        var loans = await _loans.ListOpenByMemberAsync(memberId, cancellationToken);
        return Json(loans);
    }

    [HttpPost]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Toggle(string? code, CancellationToken cancellationToken)
    {
        if (!string.Equals(Request.Headers["X-DIYLibrary"], "1", StringComparison.Ordinal))
        {
            return BadRequest(new { message = "Missing X-DIYLibrary header." });
        }

        if (!TryGetSessionMember(out var memberId))
        {
            return Unauthorized();
        }

        var result = await _loanService.ToggleAsync(memberId, code ?? "", cancellationToken);
        if (!result.Succeeded)
        {
            return BadRequest(new { message = result.Message });
        }

        return Json(new
        {
            action = result.Action.ToString(),
            message = result.Message,
            bookId = result.Book?.Id,
            title = result.Book?.Title,
            dueAt = result.Loan?.DueAt
        });
    }

    private bool CanSee(long memberId)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return true;
        }

        return TryGetSessionMember(out var sessionMember) && sessionMember == memberId;
    }

    private bool TryGetSessionMember(out long memberId)
    {
        var raw = HttpContext.Session.GetString(KioskSession.MemberId);
        return long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out memberId);
    }
}
