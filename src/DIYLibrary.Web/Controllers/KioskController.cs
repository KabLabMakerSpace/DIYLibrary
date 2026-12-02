using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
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
    private readonly ILogger<KioskController> _logger;

    public KioskController(
        IMemberRepository members,
        IBookRepository books,
        ILoanRepository loanRepository,
        ILoanService loans,
        IEventRepository events,
        IOptions<LibraryOptions> options,
        TimeProvider time,
        ILogger<KioskController> logger)
    {
        _members = members;
        _books = books;
        _loanRepository = loanRepository;
        _loans = loans;
        _events = events;
        _options = options.Value;
        _time = time;
        _logger = logger;
    }

    [HttpGet("/")]
    [HttpGet("/Kiosk")]
    public Task<IActionResult> Index(CancellationToken cancellationToken) => RenderAsync(cancellationToken);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Scan(string? code, CancellationToken cancellationToken)
    {
        var normalized = ScanCodes.Normalize(code).ToUpperInvariant();
        if (normalized.Length == 0)
        {
            SetFlash("Nothing was scanned.", "error");
            return RedirectToAction(nameof(Index));
        }

        if (normalized.Length > 128)
        {
            SetFlash("That scan was too long.", "error");
            return RedirectToAction(nameof(Index));
        }

        if (IsDuplicate(normalized))
        {
            return RedirectToAction(nameof(Index));
        }

        RememberScan(normalized);

        if (ScanCodes.IsMemberCard(normalized))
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

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Undo(CancellationToken cancellationToken)
    {
        if (!TryGetMemberId(out var memberId))
        {
            return RedirectToAction(nameof(Index));
        }

        var raw = HttpContext.Session.GetString(KioskSession.Undo);
        HttpContext.Session.Remove(KioskSession.Undo);
        if (string.IsNullOrEmpty(raw))
        {
            SetFlash("There is nothing to undo.", "error");
            return RedirectToAction(nameof(Index));
        }

        var undo = JsonSerializer.Deserialize<KioskUndo>(raw, JsonOptions);
        if (undo is null)
        {
            SetFlash("There is nothing to undo.", "error");
            return RedirectToAction(nameof(Index));
        }

        var loanIds = undo.LoanIds.Count > 0 ? undo.LoanIds : [undo.LoanId];
        var result = await _loans.UndoManyAsync(memberId, undo.Action, loanIds, cancellationToken);
        ApplyResult(result, allowUndo: false);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [HttpPost]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (TryGetMemberId(out var memberId))
        {
            await _events.AddAsync(LibraryEventType.KioskLogout, memberId, null, "Kiosk session ended.", _time.GetUtcNow(), cancellationToken);
        }

        HttpContext.Session.Clear();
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
        var member = await _members.GetByBarcodeAsync(barcode, cancellationToken);
        if (member is null)
        {
            _logger.LogInformation("Unknown membership card scanned.");
            SetFlash("Card not recognized. Ask a librarian to check the barcode.", "error");
            return RedirectToAction(nameof(Index));
        }

        if (!member.IsActive)
        {
            SetFlash("This membership card is inactive.", "error");
            return RedirectToAction(nameof(Index));
        }

        var bag = GetBag();
        HttpContext.Session.SetString(KioskSession.MemberId, member.Id.ToString(CultureInfo.InvariantCulture));
        await _events.AddAsync(LibraryEventType.MemberLogin, member.Id, null, "Card scanned at the kiosk.", _time.GetUtcNow(), cancellationToken);

        if (bag.Count == 0)
        {
            HttpContext.Session.Remove(KioskSession.Undo);
            SetFlash($"Hello, {member.Name}. Scan a book you have out to return it.", "success");
            return RedirectToAction(nameof(Index));
        }

        var checkout = await _loans.CheckoutBagAsync(member.Id, bag, cancellationToken);
        if (!checkout.Succeeded)
        {
            SetFlash(checkout.Message, "error");
            return RedirectToAction(nameof(Index));
        }

        var borrowedIds = checkout.Borrowed
            .Where(item => item.Book is not null)
            .Select(item => item.Book!.Id)
            .ToHashSet();
        SaveBag(bag.Where(id => !borrowedIds.Contains(id)).ToList());
        ApplyCheckout(checkout);
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> AddOrReturnBookAsync(string code, CancellationToken cancellationToken)
    {
        var matches = await _books.FindAllByScanCodeAsync(code, cancellationToken);
        if (matches.Count == 0)
        {
            SetFlash("That tag or ISBN is not in the catalog.", "error");
            return RedirectToAction(nameof(Index));
        }

        if (TryGetMemberId(out var memberId))
        {
            var mine = await _loanRepository.ListOpenByMemberAsync(memberId, cancellationToken);
            var owned = matches.FirstOrDefault(book => mine.Any(loan => loan.BookId == book.Id));
            if (owned is not null)
            {
                var returned = await _loans.ToggleAsync(memberId, owned.RfidTagId ?? code, cancellationToken);
                ApplyResult(returned);
                return RedirectToAction(nameof(Index));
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
            return RedirectToAction(nameof(Index));
        }

        var open = await _loanRepository.GetOpenByBookIdAsync(book.Id, cancellationToken);
        if (open is not null)
        {
            SetFlash("This book is already checked out.", "error");
            return RedirectToAction(nameof(Index));
        }

        bag.Add(book.Id);
        SaveBag(bag);
        SetFlash($"Added {book.Title}.", "success");
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> RenderAsync(CancellationToken cancellationToken)
    {
        var model = new KioskViewModel
        {
            TimeoutSeconds = _options.KioskTimeoutSeconds,
            FlashMessage = TempData["Flash"] as string,
            FlashKind = TempData["FlashKind"] as string ?? "info",
            ConfirmAction = TempData["ConfirmAction"] as string,
            ConfirmTitle = TempData["ConfirmTitle"] as string,
            ConfirmAuthor = TempData["ConfirmAuthor"] as string,
            ConfirmCover = TempData["ConfirmCover"] as string,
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
            return View("Index", model);
        }

        var member = await _members.GetByIdAsync(memberId, cancellationToken);
        if (member is null || !member.IsActive)
        {
            HttpContext.Session.Clear();
            model.CanUndo = false;
            model.Bag = [];
            return View("Index", model);
        }

        model.Member = member;
        model.Loans = await _loanRepository.ListOpenByMemberAsync(member.Id, cancellationToken);
        return View("Index", model);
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
        if (CoverUrls.IsHttp(result.Book.CoverUrl))
        {
            TempData["ConfirmCover"] = result.Book.CoverUrl;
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
                CoverUrl = CoverUrls.IsHttp(item.Book.CoverUrl) ? item.Book.CoverUrl : null,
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
        var items = new List<BagItem>();
        foreach (var bookId in GetBag())
        {
            var book = await _books.GetByIdAsync(bookId, cancellationToken);
            if (book is null)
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
