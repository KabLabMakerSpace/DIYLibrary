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
    private readonly ILoanRepository _loanRepository;
    private readonly ILoanService _loans;
    private readonly IEventRepository _events;
    private readonly LibraryOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<KioskController> _logger;

    public KioskController(
        IMemberRepository members,
        ILoanRepository loanRepository,
        ILoanService loans,
        IEventRepository events,
        IOptions<LibraryOptions> options,
        TimeProvider time,
        ILogger<KioskController> logger)
    {
        _members = members;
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
            return await SignInMemberAsync(normalized, cancellationToken);
        }

        if (!TryGetMemberId(out var memberId))
        {
            SetFlash("Scan your membership card first. Book tags come after the card.", "error");
            return RedirectToAction(nameof(Index));
        }

        var result = await _loans.ToggleAsync(memberId, normalized, cancellationToken);
        ApplyResult(result);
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

        var result = await _loans.UndoAsync(memberId, undo.Action, undo.LoanId, cancellationToken);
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
        if (!TryGetMemberId(out var memberId))
        {
            return Unauthorized();
        }

        HttpContext.Session.SetString(KioskSession.Heartbeat, _time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture));
        HttpContext.Session.SetString(KioskSession.MemberId, memberId.ToString(CultureInfo.InvariantCulture));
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

    private async Task<IActionResult> SignInMemberAsync(string barcode, CancellationToken cancellationToken)
    {
        var member = await _members.GetByBarcodeAsync(barcode, cancellationToken);
        if (member is null)
        {
            HttpContext.Session.Clear();
            _logger.LogInformation("Unknown membership card scanned.");
            SetFlash("Card not recognized. Ask a librarian to check the barcode.", "error");
            return RedirectToAction(nameof(Index));
        }

        if (!member.IsActive)
        {
            HttpContext.Session.Clear();
            SetFlash("This membership card is inactive.", "error");
            return RedirectToAction(nameof(Index));
        }

        HttpContext.Session.SetString(KioskSession.MemberId, member.Id.ToString(CultureInfo.InvariantCulture));
        HttpContext.Session.Remove(KioskSession.Undo);
        await _events.AddAsync(LibraryEventType.MemberLogin, member.Id, null, "Card scanned at the kiosk.", _time.GetUtcNow(), cancellationToken);
        SetFlash($"Hello, {member.Name}.", "success");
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
            CanUndo = !string.IsNullOrEmpty(HttpContext.Session.GetString(KioskSession.Undo))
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
        HttpContext.Session.SetString(
            KioskSession.Undo,
            JsonSerializer.Serialize(new KioskUndo { Action = action, LoanId = result.Loan.Id }, JsonOptions));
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
