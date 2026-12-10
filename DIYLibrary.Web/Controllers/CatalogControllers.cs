using DIYLibrary.Web.Data;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Web.Controllers;

[Authorize(Roles = LibraryRoles.Librarian)]
[Route("api/books")]
public sealed class CatalogBooksController : Controller
{
    private readonly IBookRepository _books;
    private readonly IOpenLibraryClient _openLibrary;

    public CatalogBooksController(IBookRepository books, IOpenLibraryClient openLibrary)
    {
        _books = books;
        _openLibrary = openLibrary;
    }

    [HttpGet("lookup")]
    public async Task<IActionResult> Lookup(string? code, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return BadRequest(new { message = "A barcode is required." });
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
            book.CoverUrl
        }));
    }

    [HttpPost("import")]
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
                message = "Open Library import is not implemented. Add the book by hand in the admin area."
            });
        }

        return Json(imported);
    }
}

[Authorize(Roles = LibraryRoles.Librarian)]
[Route("api/members")]
public sealed class CatalogMembersController : Controller
{
    private readonly IMemberRepository _members;
    private readonly LibraryOptions _options;

    public CatalogMembersController(IMemberRepository members, IOptions<LibraryOptions> options)
    {
        _members = members;
        _options = options.Value;
    }

    [HttpGet("lookup")]
    public async Task<IActionResult> Lookup(string? barcode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(barcode))
        {
            return BadRequest(new { message = $"A {_options.BadgeName.ToLowerInvariant()} barcode is required." });
        }

        var member = await _members.GetByBadgeAsync(barcode, cancellationToken);
        if (member is null)
        {
            return NotFound(new { message = "Member not found." });
        }

        return Json(new { member.Id, member.Name, member.IsActive });
    }
}

[Authorize(Roles = LibraryRoles.Librarian + "," + LibraryRoles.Member)]
[Route("api/loans")]
public sealed class CatalogLoansController : Controller
{
    private readonly IDashboardService _dashboard;

    public CatalogLoansController(IDashboardService dashboard) => _dashboard = dashboard;

    [HttpGet("open")]
    public async Task<IActionResult> Open(long memberId, CancellationToken cancellationToken)
    {
        var loans = await _dashboard.OpenLoansAsync(User, memberId, cancellationToken);
        return Json(loans);
    }
}
