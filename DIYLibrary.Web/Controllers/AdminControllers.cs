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

[Authorize(Roles = LibraryRoles.Librarian + "," + LibraryRoles.Member)]
public sealed class DashboardController : Controller
{
    private readonly IDashboardService _dashboard;
    private readonly IEventRepository _events;
    private readonly IHostReboot _reboot;
    private readonly TimeProvider _time;
    private readonly LibraryOptions _options;

    public DashboardController(
        IDashboardService dashboard,
        IEventRepository events,
        IHostReboot reboot,
        TimeProvider time,
        IOptions<LibraryOptions> options)
    {
        _dashboard = dashboard;
        _events = events;
        _reboot = reboot;
        _time = time;
        _options = options.Value;
    }

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var model = await _dashboard.LoadAsync(User, cancellationToken);
        if (model.IsPersonal)
        {
            ViewData["IdleLogout"] = true;
            ViewData["TimeoutSeconds"] = _options.KioskTimeoutSeconds;
        }

        return View(model);
    }

    [HttpGet]
    [Authorize(Roles = LibraryRoles.Librarian)]
    public IActionResult Reboot() => View();

    [HttpPost]
    [Authorize(Roles = LibraryRoles.Librarian)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reboot(CancellationToken cancellationToken)
    {
        var result = await _reboot.RequestAsync(cancellationToken);
        if (!result.Started)
        {
            ViewData["Message"] = result.Message;
            return View();
        }

        var name = User.Identity?.Name;
        var details = string.IsNullOrWhiteSpace(name)
            ? "Restarted the Raspberry Pi."
            : $"{name} restarted the Raspberry Pi.";
        await _events.AddAsync(
            LibraryEventType.HostReboot,
            LibrarianSession.MemberId(User),
            null,
            details,
            _time.GetUtcNow(),
            cancellationToken);
        return View("Rebooting");
    }
}

public sealed class AccountController : Controller
{
    private readonly ILibrarianAuthenticator _librarians;
    private readonly IEventRepository _events;
    private readonly AdminLoginThrottle _throttle;
    private readonly TimeProvider _time;
    private readonly LibraryOptions _options;
    private readonly ILogger<AccountController> _logger;

    public AccountController(
        ILibrarianAuthenticator librarians,
        IEventRepository events,
        AdminLoginThrottle throttle,
        TimeProvider time,
        IOptions<LibraryOptions> options,
        ILogger<AccountController> logger)
    {
        _librarians = librarians;
        _events = events;
        _throttle = throttle;
        _time = time;
        _options = options.Value;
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

        var librarian = await _librarians.FindLibrarianAsync(form.BadgeBarcode, cancellationToken);
        if (librarian is null)
        {
            _throttle.RecordFailure(key, now);
            _logger.LogInformation("Librarian sign-in rejected.");
            ModelState.AddModelError(string.Empty, $"That {_options.BadgeName.ToLowerInvariant()} is not a librarian {_options.BadgeName.ToLowerInvariant()}. Ask a librarian to set the Librarian flag on your membership.");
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

[Authorize(Roles = LibraryRoles.Librarian)]
public sealed class BooksController : Controller
{
    private readonly IBookRepository _books;
    private readonly IMemberRepository _members;
    private readonly IEventRepository _events;
    private readonly IOpenLibraryClient _openLibrary;
    private readonly ICoverImageService _covers;
    private readonly LibraryOptions _options;
    private readonly TimeProvider _time;

    public BooksController(
        IBookRepository books,
        IMemberRepository members,
        IEventRepository events,
        IOpenLibraryClient openLibrary,
        ICoverImageService covers,
        IOptions<LibraryOptions> options,
        TimeProvider time)
    {
        _books = books;
        _members = members;
        _events = events;
        _openLibrary = openLibrary;
        _covers = covers;
        _options = options.Value;
        _time = time;
    }

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        ViewData["Flash"] = TempData["Flash"];
        return View(new BookListViewModel
        {
            Books = await _books.ListAsync(cancellationToken)
        });
    }

    [HttpGet]
    public IActionResult Create() => View(new BookForm());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(BookForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(form);
        }

        if (!CoverUrlPolicy.IsAcceptableForSave(form.CoverUrl, _options.Covers.AllowedHosts))
        {
            ModelState.AddModelError(nameof(form.CoverUrl), "Use an https cover URL on an allowed host, or leave it blank.");
            return View(form);
        }

        var badgeClash = await FindMemberBadgeClashAsync(form.Isbn, cancellationToken);
        if (badgeClash)
        {
            ModelState.AddModelError(nameof(form.Isbn), "A member's badge already uses that code. The kiosk would read it as their badge.");
            return View(form);
        }

        var book = await _books.InsertAsync(new Book
        {
            Title = form.Title.Trim(),
            Author = form.Author,
            Isbn = form.Isbn,
            CoverUrl = form.CoverUrl,
            CopyNumber = form.CopyNumber,
            Status = BookStatus.Available,
            AddedAt = _time.GetUtcNow()
        }, cancellationToken);
        await _events.AddAsync(LibraryEventType.BookCreated, null, book.Id, $"Added \"{book.Title}\".", _time.GetUtcNow(), cancellationToken);
        TempData["Flash"] = $"Added {book.Title}.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(long id, CancellationToken cancellationToken)
    {
        var book = await _books.GetByIdAsync(id, cancellationToken);
        if (book is null)
        {
            return NotFound();
        }

        ViewData["BookStatus"] = book.Status;
        return View(new BookForm
        {
            Title = book.Title,
            Author = book.Author,
            Isbn = book.Isbn,
            CoverUrl = book.CoverUrl,
            CopyNumber = book.CopyNumber
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(long id, BookForm form, CancellationToken cancellationToken)
    {
        var book = await _books.GetByIdAsync(id, cancellationToken);
        if (book is null)
        {
            return NotFound();
        }

        ViewData["BookStatus"] = book.Status;
        if (!ModelState.IsValid)
        {
            return View(form);
        }

        // A saved cover that is unchanged stays acceptable, even when it is a stored
        // file name that the form could not take as a new value.
        var coverUnchanged = string.Equals(Blank(form.CoverUrl), Blank(book.CoverUrl), StringComparison.Ordinal);
        if (!coverUnchanged && !CoverUrlPolicy.IsAcceptableForSave(form.CoverUrl, _options.Covers.AllowedHosts))
        {
            ModelState.AddModelError(nameof(form.CoverUrl), "Use an https cover URL on an allowed host, or leave it blank.");
            return View(form);
        }

        if (await FindMemberBadgeClashAsync(form.Isbn, cancellationToken))
        {
            ModelState.AddModelError(nameof(form.Isbn), "A member's badge already uses that code. The kiosk would read it as their badge.");
            return View(form);
        }

        var updated = new Book
        {
            Id = id,
            Title = form.Title.Trim(),
            Author = form.Author,
            Isbn = form.Isbn,
            CoverUrl = form.CoverUrl,
            CopyNumber = form.CopyNumber,
            Status = book.Status,
            AddedAt = book.AddedAt
        };
        if (!await _books.UpdateAsync(updated, cancellationToken))
        {
            return NotFound();
        }

        if (!string.Equals(updated.Isbn, book.Isbn, StringComparison.Ordinal)
            || !string.Equals(updated.CoverUrl, book.CoverUrl, StringComparison.Ordinal))
        {
            _covers.Forget(book);
            _covers.Forget(updated);
        }

        await _events.AddAsync(LibraryEventType.BookUpdated, null, id, $"Edited \"{updated.Title}\".", _time.GetUtcNow(), cancellationToken);
        TempData["Flash"] = $"Saved {updated.Title}.";
        return RedirectToAction(nameof(Index));
    }

    private static string? Blank(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>
    /// True when the ISBN matches a member's badge barcode.
    /// The kiosk checks members first, so such a book could never be scanned.
    /// </summary>
    private async Task<bool> FindMemberBadgeClashAsync(string? isbn, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(isbn))
        {
            return false;
        }

        var digits = new string(isbn.Where(char.IsAsciiDigit).ToArray());
        foreach (var candidate in new[] { isbn, digits }.Where(code => !string.IsNullOrWhiteSpace(code)).Distinct())
        {
            if (await _members.GetByBadgeAsync(candidate, cancellationToken) is not null)
            {
                return true;
            }
        }

        return false;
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

        return View("Create", new BookForm
        {
            Title = imported.Title,
            Author = imported.Author,
            Isbn = form.Isbn,
            CoverUrl = imported.CoverUrl
        });
    }
}

[Authorize(Roles = LibraryRoles.Librarian)]
public sealed class MembersController : Controller
{
    private readonly IMemberRepository _members;
    private readonly IBookRepository _books;
    private readonly IEventRepository _events;
    private readonly TimeProvider _time;
    private readonly LibraryOptions _options;

    public MembersController(IMemberRepository members, IBookRepository books, IEventRepository events, TimeProvider time, IOptions<LibraryOptions> options)
    {
        _members = members;
        _books = books;
        _events = events;
        _time = time;
        _options = options.Value;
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

        if (!await ValidateBadgeAsync(form, excludeMemberId: null, cancellationToken))
        {
            return View(form);
        }

        try
        {
            var member = await _members.InsertAsync(new Member
            {
                Name = form.Name.Trim(),
                BadgeBarcode = form.BadgeBarcode,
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
            ModelState.AddModelError(nameof(form.BadgeBarcode), $"That {_options.BadgeName.ToLowerInvariant()} barcode is already registered.");
            return View(form);
        }
    }

    [HttpGet]
    public async Task<IActionResult> Edit(long id, CancellationToken cancellationToken)
    {
        var member = await _members.GetByIdAsync(id, cancellationToken);
        if (member is null)
        {
            return NotFound();
        }

        ViewData["MemberId"] = member.Id;
        return View(new MemberForm
        {
            Name = member.Name,
            BadgeBarcode = member.BadgeBarcode,
            Email = member.Email,
            Phone = member.Phone,
            IsLibrarian = member.IsLibrarian
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(long id, MemberForm form, CancellationToken cancellationToken)
    {
        var member = await _members.GetByIdAsync(id, cancellationToken);
        if (member is null)
        {
            return NotFound();
        }

        ViewData["MemberId"] = member.Id;
        if (!ModelState.IsValid || !await ValidateBadgeAsync(form, excludeMemberId: id, cancellationToken))
        {
            return View(form);
        }

        if (member.IsLibrarian && !form.IsLibrarian && await WouldRemoveLastLibrarianAsync(member, cancellationToken))
        {
            ModelState.AddModelError(nameof(form.IsLibrarian), $"{member.Name} is the only active librarian. Make someone else a librarian first.");
            return View(form);
        }

        var name = form.Name.Trim();
        try
        {
            var saved = await _members.UpdateAsync(new Member
            {
                Id = id,
                Name = name,
                BadgeBarcode = form.BadgeBarcode,
                Email = form.Email,
                Phone = form.Phone,
                IsLibrarian = form.IsLibrarian
            }, cancellationToken);
            if (!saved)
            {
                return NotFound();
            }
        }
        catch (SqliteException ex) when (SqliteErrors.IsConstraint(ex))
        {
            ModelState.AddModelError(nameof(form.BadgeBarcode), $"That {_options.BadgeName.ToLowerInvariant()} barcode is already registered.");
            return View(form);
        }

        await _events.AddAsync(
            LibraryEventType.MemberUpdated,
            id,
            null,
            $"Edited {name}.",
            _time.GetUtcNow(),
            cancellationToken);
        TempData["Flash"] = $"Saved {name}.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// A badge barcode is any code up to 64 characters with no spaces. It must be unique among members
    /// (a member's own current barcode does not count as a clash) and must not match a book's ISBN.
    /// </summary>
    private async Task<bool> ValidateBadgeAsync(MemberForm form, long? excludeMemberId, CancellationToken cancellationToken)
    {
        if (!ScanCodes.IsValidMemberBadge(form.BadgeBarcode))
        {
            ModelState.AddModelError(nameof(form.BadgeBarcode), $"A {_options.BadgeName.ToLowerInvariant()} barcode can't contain spaces.");
            return false;
        }

        var existing = await _members.GetByBadgeAsync(form.BadgeBarcode, cancellationToken);
        if (existing is not null && existing.Id != excludeMemberId)
        {
            ModelState.AddModelError(nameof(form.BadgeBarcode), $"That {_options.BadgeName.ToLowerInvariant()} barcode is already registered.");
            return false;
        }

        // The kiosk checks members before books, so a badge must not share a code with a book.
        if ((await _books.FindAllByScanCodeAsync(form.BadgeBarcode, cancellationToken)).Count > 0)
        {
            ModelState.AddModelError(nameof(form.BadgeBarcode), "A book already uses that code as its ISBN. Use a different badge barcode.");
            return false;
        }

        return true;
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
            ? $"{member.Name} is now a librarian and can open this area by scanning their badge."
            : $"{member.Name} is no longer a librarian.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<bool> WouldRemoveLastLibrarianAsync(Member member, CancellationToken cancellationToken) =>
        member is { IsActive: true, IsLibrarian: true }
        && await _members.CountActiveLibrariansAsync(cancellationToken) <= 1;
}

[Authorize(Roles = LibraryRoles.Librarian)]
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
