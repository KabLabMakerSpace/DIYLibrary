using System.Globalization;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Web.Controllers;

[Authorize]
public sealed class DashboardController : Controller
{
    private readonly IMemberRepository _members;
    private readonly IBookRepository _books;
    private readonly ILoanRepository _loans;
    private readonly IEventRepository _events;
    private readonly TimeProvider _time;

    public DashboardController(
        IMemberRepository members,
        IBookRepository books,
        ILoanRepository loans,
        IEventRepository events,
        TimeProvider time)
    {
        _members = members;
        _books = books;
        _loans = loans;
        _events = events;
        _time = time;
    }

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var open = await _loans.ListOpenAsync(cancellationToken);
        var now = _time.GetUtcNow();
        var model = new DashboardViewModel
        {
            MemberCount = await _members.CountAsync(cancellationToken),
            BookCount = await _books.CountAsync(cancellationToken),
            OpenLoanCount = open.Count,
            OverdueCount = open.Count(loan => loan.IsOverdue(now)),
            RecentEvents = await _events.ListRecentAsync(12, cancellationToken)
        };
        return View(model);
    }
}

public sealed class AccountController : Controller
{
    private readonly ILibrarianAuthenticator _librarians;
    private readonly IEventRepository _events;
    private readonly AdminLoginThrottle _throttle;
    private readonly TimeProvider _time;
    private readonly ILogger<AccountController> _logger;

    public AccountController(
        ILibrarianAuthenticator librarians,
        IEventRepository events,
        AdminLoginThrottle throttle,
        TimeProvider time,
        ILogger<AccountController> logger)
    {
        _librarians = librarians;
        _events = events;
        _throttle = throttle;
        _time = time;
        _logger = logger;
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        // The kiosk scan field is the login step. This page only remains for a posted card.
        return RedirectToAction("Checkout", "Kiosk", new { returnUrl });
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LibrarianLoginForm form, string? returnUrl, CancellationToken cancellationToken)
    {
        ViewData["ReturnUrl"] = returnUrl;
        var key = AdminLoginThrottle.KeyFor(HttpContext);
        var now = _time.GetUtcNow();
        var remaining = _throttle.RemainingLock(key, now);
        if (remaining is { } wait)
        {
            ModelState.AddModelError(string.Empty, AdminLoginThrottle.LockoutMessage(wait));
            return View(new LibrarianLoginForm());
        }

        if (!ModelState.IsValid)
        {
            return View(new LibrarianLoginForm());
        }

        var librarian = await _librarians.FindLibrarianAsync(form.CardBarcode, cancellationToken);
        if (librarian is null)
        {
            _throttle.RecordFailure(key, now);
            _logger.LogInformation("Librarian sign-in rejected.");
            ModelState.AddModelError(string.Empty, "That card is not a librarian card. Ask a librarian to set the Librarian flag on your membership.");
            return View(new LibrarianLoginForm());
        }

        _throttle.RecordSuccess(key);
        await LibrarianSession.SignInAsync(HttpContext, librarian);
        HttpContext.Session.SetString(KioskSession.MemberId, librarian.Id.ToString(CultureInfo.InvariantCulture));
        await _events.AddAsync(LibraryEventType.LibrarianLogin, librarian.Id, null, $"{librarian.Name} opened the librarian area.", now, cancellationToken);

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return Redirect(returnUrl);
        }

        return RedirectToAction("Index", "Dashboard");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        HttpContext.Session.Clear();
        return RedirectToAction("Index", "Kiosk");
    }
}

[Authorize]
public sealed class BooksController : Controller
{
    private readonly IBookRepository _books;
    private readonly IMemberRepository _members;
    private readonly IEventRepository _events;
    private readonly IOpenLibraryClient _openLibrary;
    private readonly LibraryOptions _options;
    private readonly TimeProvider _time;

    public BooksController(
        IBookRepository books,
        IMemberRepository members,
        IEventRepository events,
        IOpenLibraryClient openLibrary,
        IOptions<LibraryOptions> options,
        TimeProvider time)
    {
        _books = books;
        _members = members;
        _events = events;
        _openLibrary = openLibrary;
        _options = options.Value;
        _time = time;
    }

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        ViewData["Flash"] = TempData["Flash"];
        return View(new BookListViewModel
        {
            Books = await _books.ListAsync(cancellationToken),
            Members = await _members.ListAsync(cancellationToken)
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        await LoadLibrariansAsync(cancellationToken);
        return View(new BookForm());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(BookForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            await LoadLibrariansAsync(cancellationToken);
            return View(form);
        }

        if (!CoverUrlPolicy.IsAcceptableForSave(form.CoverUrl, _options.Covers.AllowedHosts))
        {
            ModelState.AddModelError(nameof(form.CoverUrl), "Use an https cover URL on an allowed host, or leave it blank.");
            await LoadLibrariansAsync(cancellationToken);
            return View(form);
        }

        var cardClash = await FindMemberCardClashAsync(form, cancellationToken);
        if (cardClash is not null)
        {
            ModelState.AddModelError(cardClash, "A member's card already uses that code. The kiosk would read it as their card.");
            await LoadLibrariansAsync(cancellationToken);
            return View(form);
        }

        var librarianError = await ValidateLibrarianAssignmentAsync(form.LibrarianMemberId, form.RfidTagId, cancellationToken);
        if (librarianError is not null)
        {
            ModelState.AddModelError(
                string.IsNullOrWhiteSpace(form.RfidTagId) ? nameof(form.RfidTagId) : nameof(form.LibrarianMemberId),
                librarianError);
            await LoadLibrariansAsync(cancellationToken);
            return View(form);
        }

        try
        {
            var book = await _books.InsertAsync(new Book
            {
                Title = form.Title.Trim(),
                Author = form.Author,
                Isbn = form.Isbn,
                RfidTagId = form.RfidTagId,
                CoverUrl = form.CoverUrl,
                CopyNumber = form.CopyNumber,
                Status = BookStatus.Available,
                AddedAt = _time.GetUtcNow(),
                LibrarianMemberId = form.LibrarianMemberId
            }, cancellationToken);
            await _events.AddAsync(LibraryEventType.BookCreated, null, book.Id, $"Added \"{book.Title}\".", _time.GetUtcNow(), cancellationToken);
            if (form.LibrarianMemberId is long librarianId)
            {
                var librarian = await _members.GetByIdAsync(librarianId, cancellationToken);
                await _events.AddAsync(
                    LibraryEventType.LibrarianBookAssigned,
                    librarianId,
                    book.Id,
                    $"Assigned \"{book.Title}\" as a librarian scan for {librarian?.Name ?? "a librarian"}.",
                    _time.GetUtcNow(),
                    cancellationToken);
            }
            TempData["Flash"] = $"Added {book.Title}.";
            return RedirectToAction(nameof(Index));
        }
        catch (SqliteException ex) when (SqliteErrors.IsConstraint(ex))
        {
            ModelState.AddModelError(nameof(form.RfidTagId), "That RFID tag is already assigned to a book.");
            await LoadLibrariansAsync(cancellationToken);
            return View(form);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignLibrarian(long id, long? librarianMemberId, CancellationToken cancellationToken)
    {
        var book = await _books.GetByIdAsync(id, cancellationToken);
        if (book is null)
        {
            return NotFound();
        }

        if (librarianMemberId is null or 0)
        {
            await _books.SetLibrarianMemberAsync(id, null, cancellationToken);
            await _events.AddAsync(
                LibraryEventType.LibrarianBookAssigned,
                null,
                book.Id,
                $"Cleared the librarian scan on \"{book.Title}\".",
                _time.GetUtcNow(),
                cancellationToken);
            TempData["Flash"] = $"{book.Title} is a normal catalog copy.";
            return RedirectToAction(nameof(Index));
        }

        var member = await _members.GetByIdAsync(librarianMemberId.Value, cancellationToken);
        var error = await ValidateLibrarianAssignmentAsync(member?.Id, book.RfidTagId, cancellationToken);
        if (error is not null || member is null)
        {
            TempData["Flash"] = error ?? "Choose an active librarian.";
            return RedirectToAction(nameof(Index));
        }

        await _books.SetLibrarianMemberAsync(id, member.Id, cancellationToken);
        await _events.AddAsync(
            LibraryEventType.LibrarianBookAssigned,
            member.Id,
            book.Id,
            $"Assigned \"{book.Title}\" as a librarian scan for {member.Name}.",
            _time.GetUtcNow(),
            cancellationToken);
        TempData["Flash"] = $"Scanning the tag on {book.Title} now signs in {member.Name}.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<string?> ValidateLibrarianAssignmentAsync(long? librarianMemberId, string? rfid, CancellationToken cancellationToken)
    {
        if (librarianMemberId is null or 0)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(rfid))
        {
            return "Add an RFID tag before this copy can sign a librarian in. An ISBN is shared, so it cannot.";
        }

        var member = await _members.GetByIdAsync(librarianMemberId.Value, cancellationToken);
        return member is { IsActive: true, IsLibrarian: true }
            ? null
            : "Choose an active librarian. Scanning the tag signs that person in.";
    }

    /// <summary>
    /// Returns the field whose code matches a member's card barcode, or null.
    /// The kiosk checks members first, so such a book could never be scanned.
    /// </summary>
    private async Task<string?> FindMemberCardClashAsync(BookForm form, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(form.RfidTagId)
            && await _members.GetByBarcodeAsync(form.RfidTagId, cancellationToken) is not null)
        {
            return nameof(form.RfidTagId);
        }

        if (string.IsNullOrWhiteSpace(form.Isbn))
        {
            return null;
        }

        var digits = new string(form.Isbn.Where(char.IsAsciiDigit).ToArray());
        foreach (var candidate in new[] { form.Isbn, digits }.Where(code => !string.IsNullOrWhiteSpace(code)).Distinct())
        {
            if (await _members.GetByBarcodeAsync(candidate, cancellationToken) is not null)
            {
                return nameof(form.Isbn);
            }
        }

        return null;
    }

    private async Task LoadLibrariansAsync(CancellationToken cancellationToken)
    {
        var members = await _members.ListAsync(cancellationToken);
        ViewData["Librarians"] = members.Where(member => member.IsActive && member.IsLibrarian).ToList();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Import(IsbnImportForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Flash"] = "Enter an ISBN to look up.";
            return RedirectToAction(nameof(Create));
        }

        var imported = await _openLibrary.LookupIsbnAsync(form.Isbn, cancellationToken);
        if (imported is null)
        {
            TempData["Flash"] = "Open Library import is not implemented. Enter the title and author by hand.";
            return RedirectToAction(nameof(Create));
        }

        await LoadLibrariansAsync(cancellationToken);
        return View("Create", new BookForm
        {
            Title = imported.Title,
            Author = imported.Author,
            Isbn = form.Isbn,
            CoverUrl = imported.CoverUrl
        });
    }
}

[Authorize]
public sealed class MembersController : Controller
{
    private readonly IMemberRepository _members;
    private readonly IBookRepository _books;
    private readonly IEventRepository _events;
    private readonly TimeProvider _time;

    public MembersController(IMemberRepository members, IBookRepository books, IEventRepository events, TimeProvider time)
    {
        _members = members;
        _books = books;
        _events = events;
        _time = time;
    }

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        ViewData["Flash"] = TempData["Flash"];
        return View(await _members.ListAsync(cancellationToken));
    }

    [HttpGet]
    public IActionResult Create() => View(new MemberForm());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(MemberForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(form);
        }

        if (!ScanCodes.IsValidMemberCard(form.CardBarcode))
        {
            ModelState.AddModelError(nameof(form.CardBarcode), "A card barcode can't contain spaces.");
            return View(form);
        }

        // The kiosk checks members before books, so a card must not share a code with a book.
        if ((await _books.FindAllByScanCodeAsync(form.CardBarcode, cancellationToken)).Count > 0)
        {
            ModelState.AddModelError(nameof(form.CardBarcode), "A book already uses that code as its RFID tag or ISBN. Use a different card barcode.");
            return View(form);
        }

        try
        {
            var member = await _members.InsertAsync(new Member
            {
                Name = form.Name.Trim(),
                CardBarcode = form.CardBarcode,
                Email = form.Email,
                Phone = form.Phone,
                IsActive = true,
                IsLibrarian = form.IsLibrarian,
                CreatedAt = _time.GetUtcNow()
            }, cancellationToken);
            await _events.AddAsync(
                LibraryEventType.MemberCreated,
                member.Id,
                null,
                member.IsLibrarian ? $"Added librarian {member.Name}." : $"Added {member.Name}.",
                _time.GetUtcNow(),
                cancellationToken);
            TempData["Flash"] = $"Added {member.Name}.";
            return RedirectToAction(nameof(Index));
        }
        catch (SqliteException ex) when (SqliteErrors.IsConstraint(ex))
        {
            ModelState.AddModelError(nameof(form.CardBarcode), "That card barcode is already registered.");
            return View(form);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(long id, bool active, CancellationToken cancellationToken)
    {
        var member = await _members.GetByIdAsync(id, cancellationToken);
        if (member is null)
        {
            return NotFound();
        }

        if (!active && await WouldRemoveLastLibrarianAsync(member, cancellationToken))
        {
            TempData["Flash"] = $"{member.Name} is the only active librarian. Make someone else a librarian first.";
            return RedirectToAction(nameof(Index));
        }

        await _members.SetActiveAsync(id, active, cancellationToken);
        await _events.AddAsync(
            LibraryEventType.MemberUpdated,
            id,
            null,
            active ? $"Reactivated {member.Name}." : $"Deactivated {member.Name}.",
            _time.GetUtcNow(),
            cancellationToken);
        TempData["Flash"] = active ? $"{member.Name} can borrow again." : $"{member.Name} is inactive.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetLibrarian(long id, bool librarian, CancellationToken cancellationToken)
    {
        var member = await _members.GetByIdAsync(id, cancellationToken);
        if (member is null)
        {
            return NotFound();
        }

        if (!librarian && await WouldRemoveLastLibrarianAsync(member, cancellationToken))
        {
            TempData["Flash"] = $"{member.Name} is the only active librarian. Make someone else a librarian first.";
            return RedirectToAction(nameof(Index));
        }

        await _members.SetLibrarianAsync(id, librarian, cancellationToken);
        await _events.AddAsync(
            LibraryEventType.MemberUpdated,
            id,
            null,
            librarian ? $"Made {member.Name} a librarian." : $"Removed librarian access from {member.Name}.",
            _time.GetUtcNow(),
            cancellationToken);
        TempData["Flash"] = librarian
            ? $"{member.Name} is now a librarian and can open this area by scanning their card or an assigned book."
            : $"{member.Name} is no longer a librarian.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<bool> WouldRemoveLastLibrarianAsync(Member member, CancellationToken cancellationToken) =>
        member is { IsActive: true, IsLibrarian: true }
        && await _members.CountActiveLibrariansAsync(cancellationToken) <= 1;
}

[Authorize]
public sealed class LoansController : Controller
{
    private readonly ILoanRepository _loans;
    private readonly ILoanService _loanService;
    private readonly TimeProvider _time;

    public LoansController(ILoanRepository loans, ILoanService loanService, TimeProvider time)
    {
        _loans = loans;
        _loanService = loanService;
        _time = time;
    }

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        ViewData["Flash"] = TempData["Flash"];
        ViewData["Now"] = _time.GetUtcNow();
        return View(await _loans.ListOpenAsync(cancellationToken));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Return(long id, CancellationToken cancellationToken)
    {
        var result = await _loanService.ForceReturnAsync(id, cancellationToken);
        TempData["Flash"] = result.Message;
        return RedirectToAction(nameof(Index));
    }
}
