using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Web.Controllers;

public sealed class KioskController : Controller
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMilliseconds(400);

    private readonly IMemberRepository _members;
    private readonly IBookRepository _books;
    private readonly ILoanRepository _loanRepository;
    private readonly ILoanService _loans;
    private readonly IEventRepository _events;
    private readonly LibraryOptions _options;
    private readonly TimeProvider _time;
    private readonly ICoverImageService _covers;
    private readonly AdminLoginThrottle _throttle;
    private readonly ILogger<KioskController> _logger;

    public KioskController(
        IMemberRepository members,
        IBookRepository books,
        ILoanRepository loanRepository,
        ILoanService loans,
        IEventRepository events,
        IOptions<LibraryOptions> options,
        TimeProvider time,
        ICoverImageService covers,
        AdminLoginThrottle throttle,
        ILogger<KioskController> logger)
    {
        _members = members;
        _books = books;
        _loanRepository = loanRepository;
        _loans = loans;
        _events = events;
        _options = options.Value;
        _time = time;
        _covers = covers;
        _throttle = throttle;
        _logger = logger;
    }

    [HttpGet("/")]
    [HttpGet("/Kiosk")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var books = await _books.ListAsync(cancellationToken);
        return View("Home", new KioskHomeViewModel
        {
            CatalogCount = books.Count,
            Books = books.Where(book => book.Status == BookStatus.Available).ToList()
        });
    }

    [HttpGet]
    public Task<IActionResult> Checkout(string? returnUrl, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            HttpContext.Session.SetString(KioskSession.LibrarianReturnUrl, returnUrl);
        }

        return RenderAsync(cancellationToken);
    }

    [HttpGet]
    public async Task<IActionResult> Cover(long id, CancellationToken cancellationToken)
    {
        var book = await _books.GetByIdAsync(id, cancellationToken);
        if (book is null)
        {
            return NotFound();
        }

        var bytes = await _covers.TryGetAsync(book, cancellationToken);
        if (bytes is null)
        {
            // A missing cover must not stick in the browser. The next visit should
            // see the image once the cache has it.
            Response.Headers["Cache-Control"] = "no-store";
            return File(System.Text.Encoding.UTF8.GetBytes(PlaceholderSvg(book)), "image/svg+xml");
        }

        var etag = "\"" + Convert.ToHexString(SHA256.HashData(bytes))[..16] + "\"";
        Response.Headers.ETag = etag;
        Response.Headers["Cache-Control"] = "public, max-age=86400";
        if (Request.Headers.IfNoneMatch.ToString().Contains(etag, StringComparison.Ordinal))
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        return File(bytes, ImageContentType(bytes));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Scan(string? code, CancellationToken cancellationToken)
    {
        var normalized = ScanCodes.Normalize(code).ToUpperInvariant();
        if (normalized.Length == 0)
        {
            SetFlash("Nothing was scanned.", "error");
            return RedirectToAction(nameof(Checkout));
        }

        if (normalized.Length > 128)
        {
            SetFlash("That scan was too long.", "error");
            return RedirectToAction(nameof(Checkout));
        }

        if (IsDuplicate(normalized))
        {
            return RedirectToAction(nameof(Checkout));
        }

        RememberScan(normalized);

        // A code with the old M- prefix is always a membership badge.
        // Any other code is a badge when a member has it, and otherwise a book.
        if (ScanCodes.IsMemberBadge(normalized)
            || await _members.GetByBadgeAsync(normalized, cancellationToken) is not null)
        {
            return await FinishWithCardAsync(normalized, cancellationToken);
        }

        return await AddOrReturnBookAsync(normalized, cancellationToken);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Remove(long bookId)
    {
        var bag = GetBag();
        if (bag.Remove(bookId))
        {
            SaveBag(bag);
            SetFlash("Removed from your book bag.", "success");
        }

        return RedirectToAction(nameof(Checkout));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Undo(CancellationToken cancellationToken)
    {
        if (!TryGetMemberId(out var memberId))
        {
            return RedirectToAction(nameof(Checkout));
        }

        var raw = HttpContext.Session.GetString(KioskSession.Undo);
        HttpContext.Session.Remove(KioskSession.Undo);
        if (string.IsNullOrEmpty(raw))
        {
            SetFlash("There is nothing to undo.", "error");
            return RedirectToAction(nameof(Checkout));
        }

        var undo = JsonSerializer.Deserialize<KioskUndo>(raw, JsonOptions);
        if (undo is null)
        {
            SetFlash("There is nothing to undo.", "error");
            return RedirectToAction(nameof(Checkout));
        }

        var loanIds = undo.LoanIds.Count > 0 ? undo.LoanIds : [undo.LoanId];
        var result = await _loans.UndoManyAsync(memberId, undo.Action, loanIds, cancellationToken);
        ApplyResult(result, allowUndo: false);
        return RedirectToAction(nameof(Checkout));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (TryGetMemberId(out var memberId))
        {
            await _events.AddAsync(LibraryEventType.KioskLogout, memberId, null, "Kiosk session ended.", _time.GetUtcNow(), cancellationToken);
        }
        else if (LibrarianSession.MemberId(User) is long librarianId)
        {
            await _events.AddAsync(LibraryEventType.KioskLogout, librarianId, null, "Librarian session ended.", _time.GetUtcNow(), cancellationToken);
        }

        HttpContext.Session.Clear();
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Pulse()
    {
        var hasMember = TryGetMemberId(out var memberId);
        var bag = GetBag();
        if (!hasMember && bag.Count == 0)
        {
            return Unauthorized();
        }

        HttpContext.Session.SetString(KioskSession.Heartbeat, _time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture));
        if (hasMember)
        {
            HttpContext.Session.SetString(KioskSession.MemberId, memberId.ToString(CultureInfo.InvariantCulture));
        }

        SaveBag(bag);
        return NoContent();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel
        {
            RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier
        });
    }

    private async Task<IActionResult> FinishWithCardAsync(string barcode, CancellationToken cancellationToken)
    {
        if (LockedResult() is { } locked)
        {
            return locked;
        }

        var member = await _members.GetByBadgeAsync(barcode, cancellationToken);
        if (member is null)
        {
            _throttle.RecordFailure(AdminLoginThrottle.KeyFor(HttpContext), _time.GetUtcNow());
            _logger.LogInformation("Unknown membership badge scanned.");
            await SignOutLibrarianAsync();
            SetFlash($"{_options.BadgeName} not recognized. Ask a librarian to check the barcode.", "error");
            return RedirectToAction(nameof(Checkout));
        }

        if (!member.IsActive)
        {
            await SignOutLibrarianAsync();
            SetFlash($"This membership {_options.BadgeName.ToLowerInvariant()} is inactive.", "error");
            return RedirectToAction(nameof(Checkout));
        }

        var bag = GetBag();
        if (member.IsLibrarian)
        {
            await SignInLibrarianAsync(member, $"{member.Name} opened the librarian area by scanning their card.", cancellationToken);
        }
        else if (bag.Count == 0 && IsDashboardHomeReturn())
        {
            // Any active member can open the home dashboard. The id is the member just
            // resolved from this badge. A return URL to another admin page stays librarian-only.
            await LibrarianSession.SignInMemberAsync(HttpContext, member);
        }
        else
        {
            await SignOutLibrarianAsync();
            ClearLibrarianReturn();
        }

        HttpContext.Session.SetString(KioskSession.MemberId, member.Id.ToString(CultureInfo.InvariantCulture));
        await _events.AddAsync(LibraryEventType.MemberLogin, member.Id, null, $"{_options.BadgeName} scanned at the kiosk.", _time.GetUtcNow(), cancellationToken);

        if (bag.Count == 0)
        {
            HttpContext.Session.Remove(KioskSession.Undo);
            if (member.IsLibrarian)
            {
                SetFlash($"Hello, {member.Name}. Librarian tools are open.", "success");
                return RedirectAfterLibrarianSignIn();
            }

            if (IsDashboardHomeReturn())
            {
                return RedirectAfterLibrarianSignIn();
            }

            SetFlash($"Hello, {member.Name}. Scan a book you have out to return it.", "success");
            return RedirectToAction(nameof(Checkout));
        }

        var checkout = await _loans.CheckoutBagAsync(member.Id, bag, cancellationToken);
        if (!checkout.Succeeded)
        {
            SetFlash(checkout.Message, "error");
            ClearLibrarianReturn();
            return RedirectToAction(nameof(Checkout));
        }

        var borrowedIds = checkout.Borrowed
            .Where(item => item.Book is not null)
            .Select(item => item.Book!.Id)
            .ToHashSet();
        SaveBag(bag.Where(id => !borrowedIds.Contains(id)).ToList());
        ApplyCheckout(checkout);
        ClearLibrarianReturn();
        return RedirectToAction(nameof(Checkout));
    }

    private async Task<IActionResult> AddOrReturnBookAsync(string code, CancellationToken cancellationToken)
    {
        var matches = await _books.FindAllByScanCodeAsync(code, cancellationToken);
        if (matches.Count == 0)
        {
            // The code matched no member and no book. It may be a mistyped or guessed badge,
            // so it counts toward the same lockout as an unknown M- badge.
            _throttle.RecordFailure(AdminLoginThrottle.KeyFor(HttpContext), _time.GetUtcNow());
            SetFlash("That badge or barcode is not in the catalog.", "error");
            return RedirectToAction(nameof(Checkout));
        }

        if (TryGetMemberId(out var memberId))
        {
            var mine = await _loanRepository.ListOpenByMemberAsync(memberId, cancellationToken);
            var owned = matches.FirstOrDefault(book => mine.Any(loan => loan.BookId == book.Id));
            if (owned is not null)
            {
                var returned = await _loans.ToggleAsync(memberId, code, cancellationToken);
                ApplyResult(returned);
                return RedirectToAction(nameof(Checkout));
            }
        }

        var bag = GetBag();
        var book = matches
            .Where(item => item.Status == BookStatus.Available && !bag.Contains(item.Id))
            .OrderBy(item => item.CopyNumber)
            .FirstOrDefault();
        if (book is null)
        {
            SetFlash(
                matches.Any(item => bag.Contains(item.Id))
                    ? "That book is already in your bag."
                    : "This book is already checked out.",
                "error");
            return RedirectToAction(nameof(Checkout));
        }

        var open = await _loanRepository.GetOpenByBookIdAsync(book.Id, cancellationToken);
        if (open is not null)
        {
            SetFlash("This book is already checked out.", "error");
            return RedirectToAction(nameof(Checkout));
        }

        bag.Add(book.Id);
        SaveBag(bag);
        SetFlash($"Added {book.Title}.", "success");
        return RedirectToAction(nameof(Checkout));
    }

    private async Task<IActionResult> RenderAsync(CancellationToken cancellationToken)
    {
        var memberHome = IsDashboardHomeReturn();
        var model = new KioskViewModel
        {
            TimeoutSeconds = _options.KioskTimeoutSeconds,
            PromptForLibrarian = User.Identity?.IsAuthenticated != true
                && !memberHome
                && !string.IsNullOrEmpty(HttpContext.Session.GetString(KioskSession.LibrarianReturnUrl)),
            PromptForMemberHome = User.Identity?.IsAuthenticated != true && memberHome,
            FlashMessage = TempData["Flash"] as string,
            FlashKind = TempData["FlashKind"] as string ?? "info",
            ConfirmAction = TempData["ConfirmAction"] as string,
            ConfirmTitle = TempData["ConfirmTitle"] as string,
            ConfirmAuthor = TempData["ConfirmAuthor"] as string,
            ConfirmCover = TempData["ConfirmCover"] as string,
            ConfirmBookId = long.TryParse(TempData["ConfirmBookId"] as string, NumberStyles.None, CultureInfo.InvariantCulture, out var confirmBookId)
                ? confirmBookId
                : null,
            ConfirmCoverVersion = TempData["ConfirmCoverVersion"] as string,
            CanUndo = !string.IsNullOrEmpty(HttpContext.Session.GetString(KioskSession.Undo)),
            Bag = await LoadBagAsync(cancellationToken),
            ConfirmLines = ReadConfirmLines()
        };

        if (TempData["ConfirmDue"] is string dueRaw
            && DateTimeOffset.TryParse(dueRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var due))
        {
            model.ConfirmDue = due;
        }

        if (!TryGetMemberId(out var memberId))
        {
            return View("Checkout", model);
        }

        var member = await _members.GetByIdAsync(memberId, cancellationToken);
        if (member is null || !member.IsActive)
        {
            HttpContext.Session.Clear();
            model.CanUndo = false;
            model.Bag = [];
            return View("Checkout", model);
        }

        model.Member = member;
        model.Loans = await _loanRepository.ListOpenByMemberAsync(member.Id, cancellationToken);
        return View("Checkout", model);
    }

    private void ApplyResult(LoanResult result, bool allowUndo = true)
    {
        SetFlash(result.Message, result.Succeeded ? "success" : "error");
        if (!result.Succeeded || result.Book is null || result.Loan is null || result.Action is null)
        {
            if (!allowUndo)
            {
                HttpContext.Session.Remove(KioskSession.Undo);
            }

            return;
        }

        TempData["ConfirmAction"] = result.Action.Value.ToString();
        TempData["ConfirmTitle"] = result.Book.Title;
        TempData["ConfirmAuthor"] = result.Book.Author;
        if (CoverUrls.IsHttps(result.Book.CoverUrl))
        {
            TempData["ConfirmCover"] = result.Book.CoverUrl;
            TempData["ConfirmBookId"] = result.Book.Id.ToString(CultureInfo.InvariantCulture);
            TempData["ConfirmCoverVersion"] = CoverVersion.For(result.Book);
        }

        if (result.Action == LoanAction.Borrowed)
        {
            TempData["ConfirmDue"] = result.Loan.DueAt.ToString("O", CultureInfo.InvariantCulture);
        }

        if (!allowUndo || result.Action == LoanAction.Undone)
        {
            HttpContext.Session.Remove(KioskSession.Undo);
            return;
        }

        var action = result.Action == LoanAction.Borrowed ? KioskUndoAction.Borrow : KioskUndoAction.Return;
        RememberUndo(action, [result.Loan.Id]);
    }

    private void ApplyCheckout(BagCheckoutResult checkout)
    {
        SetFlash(checkout.Message, "success");
        var lines = checkout.Borrowed
            .Where(item => item.Book is not null && item.Loan is not null)
            .Select(item => new CheckoutLine
            {
                Title = item.Book!.Title,
                Author = item.Book.Author,
                BookId = item.Book!.Id,
                CoverUrl = CoverUrls.IsHttps(item.Book.CoverUrl) ? item.Book.CoverUrl : null,
                CoverVersion = CoverVersion.For(item.Book),
                DueAt = item.Loan!.DueAt
            })
            .ToList();
        TempData["ConfirmAction"] = LoanAction.Borrowed.ToString();
        TempData["ConfirmLines"] = JsonSerializer.Serialize(lines, JsonOptions);
        if (lines.Count == 1)
        {
            TempData["ConfirmTitle"] = lines[0].Title;
            TempData["ConfirmAuthor"] = lines[0].Author;
            TempData["ConfirmCover"] = lines[0].CoverUrl;
            TempData["ConfirmBookId"] = lines[0].BookId.ToString(CultureInfo.InvariantCulture);
            TempData["ConfirmCoverVersion"] = lines[0].CoverVersion;
            TempData["ConfirmDue"] = lines[0].DueAt.ToString("O", CultureInfo.InvariantCulture);
        }

        var loanIds = checkout.Borrowed.Where(item => item.Loan is not null).Select(item => item.Loan!.Id).ToList();
        RememberUndo(KioskUndoAction.Borrow, loanIds);
    }

    private void RememberUndo(string action, IReadOnlyList<long> loanIds)
    {
        HttpContext.Session.SetString(
            KioskSession.Undo,
            JsonSerializer.Serialize(new KioskUndo
            {
                Action = action,
                LoanId = loanIds.FirstOrDefault(),
                LoanIds = loanIds.ToList()
            }, JsonOptions));
    }

    private List<long> GetBag()
    {
        var raw = HttpContext.Session.GetString(KioskSession.Bag);
        if (string.IsNullOrEmpty(raw))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<long>>(raw, JsonOptions) ?? [];
    }

    private void SaveBag(IReadOnlyList<long> bookIds)
    {
        if (bookIds.Count == 0)
        {
            HttpContext.Session.Remove(KioskSession.Bag);
            return;
        }

        HttpContext.Session.SetString(KioskSession.Bag, JsonSerializer.Serialize(bookIds, JsonOptions));
    }

    private async Task<IReadOnlyList<BagItem>> LoadBagAsync(CancellationToken cancellationToken)
    {
        var ids = GetBag();
        if (ids.Count == 0)
        {
            return [];
        }

        var books = (await _books.GetByIdsAsync(ids, cancellationToken)).ToDictionary(book => book.Id);
        var items = new List<BagItem>();
        foreach (var bookId in ids)
        {
            if (!books.TryGetValue(bookId, out var book))
            {
                continue;
            }

            items.Add(new BagItem
            {
                BookId = book.Id,
                Title = book.Title,
                Author = book.Author,
                CoverUrl = book.CoverUrl
            });
        }

        return items;
    }

    private static string ImageContentType(byte[] bytes)
    {
        if (bytes.Length > 2 && bytes[0] == 0xFF && bytes[1] == 0xD8)
        {
            return "image/jpeg";
        }

        if (bytes.Length > 3 && bytes[0] == 0x89 && bytes[1] == 0x50)
        {
            return "image/png";
        }

        if (bytes.Length > 3 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I')
        {
            return "image/gif";
        }

        return "image/webp";
    }

    private static string PlaceholderSvg(Book book)
    {
        var title = System.Net.WebUtility.HtmlEncode(book.Title);
        var author = System.Net.WebUtility.HtmlEncode(book.Author ?? "DIYLibrary");
        return $"""
            <svg xmlns="http://www.w3.org/2000/svg" width="300" height="450" viewBox="0 0 300 450">
              <rect width="300" height="450" rx="18" fill="#0d6efd"/>
              <rect x="16" y="16" width="268" height="418" rx="12" fill="#86b6fe"/>
              <text x="150" y="200" text-anchor="middle" font-family="sans-serif" font-size="28" font-weight="700" fill="#212529">{title}</text>
              <text x="150" y="250" text-anchor="middle" font-family="sans-serif" font-size="20" fill="#212529">{author}</text>
            </svg>
            """;
    }

    private List<CheckoutLine> ReadConfirmLines()
    {
        if (TempData["ConfirmLines"] is not string raw || string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<CheckoutLine>>(raw, JsonOptions) ?? [];
    }

    private void SetFlash(string message, string kind)
    {
        TempData["Flash"] = message;
        TempData["FlashKind"] = kind;
    }

    private async Task SignInLibrarianAsync(Member librarian, string detail, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        _throttle.RecordSuccess(AdminLoginThrottle.KeyFor(HttpContext));
        await LibrarianSession.SignInAsync(HttpContext, librarian);
        HttpContext.Session.SetString(KioskSession.MemberId, librarian.Id.ToString(CultureInfo.InvariantCulture));
        await _events.AddAsync(LibraryEventType.LibrarianLogin, librarian.Id, null, detail, now, cancellationToken);
    }

    private Task SignOutLibrarianAsync() =>
        HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

    private IActionResult? LockedResult()
    {
        var remaining = _throttle.RemainingLock(AdminLoginThrottle.KeyFor(HttpContext), _time.GetUtcNow());
        if (remaining is not { } wait)
        {
            return null;
        }

        SetFlash(AdminLoginThrottle.LockoutMessage(wait), "error");
        return RedirectToAction(nameof(Checkout));
    }

    private void ClearLibrarianReturn() => HttpContext.Session.Remove(KioskSession.LibrarianReturnUrl);

    private bool IsDashboardHomeReturn()
    {
        var returnUrl = HttpContext.Session.GetString(KioskSession.LibrarianReturnUrl);
        if (string.IsNullOrEmpty(returnUrl) || !Url.IsLocalUrl(returnUrl))
        {
            return false;
        }

        var path = returnUrl;
        var query = path.IndexOfAny(['?', '#']);
        if (query >= 0)
        {
            path = path[..query];
        }

        path = path.TrimEnd('/');
        return path.Equals("/Dashboard", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/Dashboard/Index", StringComparison.OrdinalIgnoreCase);
    }

    private IActionResult RedirectAfterLibrarianSignIn()
    {
        var returnUrl = HttpContext.Session.GetString(KioskSession.LibrarianReturnUrl);
        ClearLibrarianReturn();
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return Redirect(returnUrl);
        }

        return RedirectToAction(nameof(Checkout));
    }

    private bool TryGetMemberId(out long memberId)
    {
        var raw = HttpContext.Session.GetString(KioskSession.MemberId);
        return long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out memberId);
    }

    private bool IsDuplicate(string normalized)
    {
        var lastCode = HttpContext.Session.GetString(KioskSession.LastCode);
        var lastAtRaw = HttpContext.Session.GetString(KioskSession.LastCodeAt);
        if (!string.Equals(lastCode, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!DateTimeOffset.TryParse(lastAtRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var lastAt))
        {
            return false;
        }

        return _time.GetUtcNow() - lastAt < DuplicateWindow;
    }

    private void RememberScan(string normalized)
    {
        HttpContext.Session.SetString(KioskSession.LastCode, normalized);
        HttpContext.Session.SetString(KioskSession.LastCodeAt, _time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture));
    }
}
