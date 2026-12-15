using DIYLibrary.Web.Data;
using DIYLibrary.Web.Hubs;
using DIYLibrary.Web.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Web.Services;

public sealed class RfidReaderService : BackgroundService
{
    private readonly LibraryOptions _options;
    private readonly IHubContext<RfidHub> _hub;
    private readonly ILogger<RfidReaderService> _logger;

    public RfidReaderService(IOptions<LibraryOptions> options, IHubContext<RfidHub> hub, ILogger<RfidReaderService> logger)
    {
        _options = options.Value;
        _hub = hub;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enum.TryParse<RfidMode>(_options.RfidMode, ignoreCase: true, out var mode))
        {
            _logger.LogError("RFID reader not started. Unknown mode {Mode}.", _options.RfidMode);
            return;
        }

        if (mode == RfidMode.Keyboard)
        {
            _logger.LogInformation("RFID mode is Keyboard. Tag reads arrive as keyboard wedges; GPIO polling is off.");
            return;
        }

        // GPIO readers (Mfrc522 and Pn532) are not implemented. Keyboard mode is the working path.
        _ = _hub;
        _logger.LogWarning(
            "RFID mode {Mode} is not implemented. The kiosk is not reading GPIO tags. Use Keyboard mode with a USB keyboard-emulation reader.",
            mode);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Host is stopping.
        }
    }
}

public sealed class ReminderService : BackgroundService
{
    private readonly LibraryOptions _options;
    private readonly TimeProvider _time;
    private readonly ILoanRepository _loans;
    private readonly ILogger<ReminderService> _logger;

    public ReminderService(
        IOptions<LibraryOptions> options,
        TimeProvider time,
        ILoanRepository loans,
        ILogger<ReminderService> logger)
    {
        _options = options.Value;
        _time = time;
        _loans = loans;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Overdue reminder checks are scheduled for {Hour}:00 local. Email is not implemented, so no messages will be sent.",
            _options.Reminder.HourLocal);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(LocalSchedule.DelayUntilHour(_time, _options.Reminder.HourLocal), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                var open = await _loans.ListOpenAsync(stoppingToken);
                var overdue = open.Where(loan => loan.IsOverdue(_time.GetUtcNow())).ToList();
                _logger.LogInformation(
                    "Overdue reminder check found {Count} overdue loan(s). Email is not implemented, so nothing was sent.",
                    overdue.Count);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Overdue reminder run failed.");
            }
        }
    }
}

public sealed class BackupService : BackgroundService
{
    private readonly LibraryOptions _options;
    private readonly TimeProvider _time;
    private readonly IDbConnectionFactory _db;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<BackupService> _logger;

    public BackupService(
        IOptions<LibraryOptions> options,
        TimeProvider time,
        IDbConnectionFactory db,
        IHostEnvironment environment,
        ILogger<BackupService> logger)
    {
        _options = options.Value;
        _time = time;
        _db = db;
        _environment = environment;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "SQLite backups are scheduled for {Hour}:00 local, into {Target}.",
            _options.Backup.HourLocal,
            _options.Backup.TargetDirectory);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(LocalSchedule.DelayUntilHour(_time, _options.Backup.HourLocal), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Nightly SQLite backup failed.");
            }
        }
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken = default)
    {
        var targetDirectory = AppPaths.Resolve(_options.Backup.TargetDirectory, _environment.ContentRootPath);
        Directory.CreateDirectory(targetDirectory);
        var stamp = _time.GetLocalNow().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var destinationPath = Path.Combine(targetDirectory, $"library-{stamp}.db");

        await using var source = await _db.OpenAsync(cancellationToken);
        await using var destination = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={destinationPath};Pooling=False");
        await destination.OpenAsync(cancellationToken);
        source.BackupDatabase(destination);
        _logger.LogInformation(
            "SQLite backup written to {Path}. Copying that file to git is not implemented.",
            destinationPath);
    }
}

public interface IOpenLibraryClient
{
    Task<ImportedBook?> LookupIsbnAsync(string isbn, CancellationToken cancellationToken = default);
}

public sealed record ImportedBook(string Title, string? Author, string? CoverUrl);

public sealed class OpenLibraryClient : IOpenLibraryClient
{
    private readonly ILogger<OpenLibraryClient> _logger;

    public OpenLibraryClient(ILogger<OpenLibraryClient> logger) => _logger = logger;

    public Task<ImportedBook?> LookupIsbnAsync(string isbn, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Open Library import is not implemented. ISBN {Isbn} was not looked up.", isbn);
        return Task.FromResult<ImportedBook?>(null);
    }
}

public interface ILibrarianAuthenticator
{
    Task<Member?> FindLibrarianAsync(string cardBarcode, CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves a kiosk scan to an active librarian.
    /// A membership card (with or without the M- prefix) matches <see cref="FindLibrarianAsync"/>.
    /// A book matches only when its RFID tag is assigned to an active librarian.
    /// An ISBN never matches, and a book that is merely on loan does not match.
    /// </summary>
    Task<Member?> FindLibrarianByScanAsync(string code, CancellationToken cancellationToken = default);
}

/// <summary>
/// A librarian is an active member whose IsLibrarian flag is set.
/// They sign in by scanning their own card, or a book copy assigned to them, at the kiosk.
/// </summary>
public sealed class LibrarianAuthenticator : ILibrarianAuthenticator
{
    private readonly IMemberRepository _members;
    private readonly IBookRepository _books;

    public LibrarianAuthenticator(IMemberRepository members, IBookRepository books)
    {
        _members = members;
        _books = books;
    }

    public async Task<Member?> FindLibrarianAsync(string cardBarcode, CancellationToken cancellationToken = default)
    {
        var code = ScanCodes.Normalize(cardBarcode);
        if (!ScanCodes.IsValidMemberCard(code))
        {
            return null;
        }

        var member = await _members.GetByBarcodeAsync(code, cancellationToken);
        return member is { IsActive: true, IsLibrarian: true } ? member : null;
    }

    public async Task<Member?> FindLibrarianByScanAsync(string code, CancellationToken cancellationToken = default)
    {
        var normalized = ScanCodes.Normalize(code);
        if (ScanCodes.HasMemberPrefix(normalized))
        {
            return await FindLibrarianAsync(normalized, cancellationToken);
        }

        if (await _members.GetByBarcodeAsync(normalized, cancellationToken) is { } cardholder)
        {
            return cardholder is { IsActive: true, IsLibrarian: true } ? cardholder : null;
        }

        var book = await _books.FindLibrarianCredentialByRfidAsync(normalized, cancellationToken);
        if (book?.LibrarianMemberId is not long memberId)
        {
            return null;
        }

        var member = await _members.GetByIdAsync(memberId, cancellationToken);
        return member is { IsActive: true, IsLibrarian: true } ? member : null;
    }
}

public sealed class AdminLoginThrottle
{
    public const int FailuresBeforeDelay = 5;
    private static readonly TimeSpan BaseDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(15);
    private readonly object _gate = new();
    private readonly Dictionary<string, Attempt> _attempts = new();

    public static string KeyFor(HttpContext httpContext) =>
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    public static string LockoutMessage(TimeSpan remaining)
    {
        var seconds = Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds));
        return $"Too many attempts. Wait {seconds} seconds and try again.";
    }

    public bool IsLocked(string key, DateTimeOffset now) => RemainingLock(key, now) is not null;

    public TimeSpan? RemainingLock(string key, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_attempts.TryGetValue(key, out var attempt) || attempt.LockedUntil is not { } until || until <= now)
            {
                return null;
            }

            return until - now;
        }
    }

    public void RecordFailure(string key, DateTimeOffset now)
    {
        lock (_gate)
        {
            var failures = _attempts.TryGetValue(key, out var attempt) ? attempt.Failures + 1 : 1;
            DateTimeOffset? lockedUntil = null;
            if (failures >= FailuresBeforeDelay)
            {
                var steps = Math.Min(failures - FailuresBeforeDelay, 10);
                var delay = TimeSpan.FromTicks((long)(BaseDelay.Ticks * Math.Pow(2, steps)));
                if (delay > MaxDelay)
                {
                    delay = MaxDelay;
                }

                lockedUntil = now.Add(delay);
            }

            _attempts[key] = new Attempt(failures, lockedUntil);
        }
    }

    public void RecordSuccess(string key)
    {
        lock (_gate)
        {
            _attempts.Remove(key);
        }
    }

    private sealed record Attempt(int Failures, DateTimeOffset? LockedUntil);
}
