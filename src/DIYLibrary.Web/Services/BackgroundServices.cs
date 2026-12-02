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

        // TODO: Open Iot.Device.Bindings Mfrc522 (SPI) or Pn532 (I2C) and poll for 13.56 MHz tags.
        // On each stable UID, push it to the kiosk page:
        //   await _hub.Clients.All.SendAsync("tagRead", uid, stoppingToken);
        // Until that reader is wired, use a USB keyboard-emulation reader (Library:RfidMode = Keyboard).
        _ = _hub;
        _logger.LogWarning(
            "RFID mode {Mode} is not implemented yet. Use a USB keyboard-emulation reader, or finish the Iot.Device.Bindings polling TODO in RfidReaderService.",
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
            "Overdue reminders are scheduled for {Hour}:00 local. SMTP delivery is not implemented yet.",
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
                // TODO: Group overdue loans by member email and send one message per member
                // through Library:Smtp (host, port, credentials, from). Do not log message bodies or the SMTP password.
                _logger.LogInformation(
                    "Reminder run found {Count} overdue loan(s). Email delivery is still a TODO.",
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
        _logger.LogInformation("SQLite backup written to {Path}.", destinationPath);
        // TODO: when the backup target is a git checkout, commit the snapshot and push it.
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
        // TODO: GET https://openlibrary.org/isbn/{isbn}.json with a short timeout.
        // Cover image: https://covers.openlibrary.org/b/isbn/{isbn}-L.jpg
        // Map title and authors. Return null on any failure so the kiosk keeps working offline.
        _logger.LogInformation("Open Library import is not implemented yet (ISBN {Isbn}).", isbn);
        return Task.FromResult<ImportedBook?>(null);
    }
}

public interface IAdminCredentialVerifier
{
    bool Verify(string pin);
}

public sealed class AdminCredentialVerifier : IAdminCredentialVerifier
{
    private readonly AdminOptions _admin;
    private readonly bool _production;

    public AdminCredentialVerifier(IOptions<LibraryOptions> options, IHostEnvironment environment)
    {
        _admin = options.Value.Admin;
        _production = environment.IsProduction();
    }

    public bool Verify(string pin)
    {
        if (string.IsNullOrEmpty(pin))
        {
            return false;
        }

        if (PinHasher.LooksValid(_admin.PinHash))
        {
            return PinHasher.Verify(pin, _admin.PinHash);
        }

        if (_production || string.IsNullOrEmpty(_admin.Pin))
        {
            return false;
        }

        var left = System.Text.Encoding.UTF8.GetBytes(_admin.Pin);
        var right = System.Text.Encoding.UTF8.GetBytes(pin);
        return left.Length == right.Length && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(left, right);
    }
}

public sealed class AdminLoginThrottle
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Attempt> _attempts = new();
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Lockout = TimeSpan.FromMinutes(1);
    private const int Limit = 8;

    public bool IsLocked(string key, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_attempts.TryGetValue(key, out var attempt))
            {
                return false;
            }

            if (attempt.LockedUntil is { } until && until > now)
            {
                return true;
            }

            if (now - attempt.WindowStart > Window)
            {
                _attempts.Remove(key);
            }

            return false;
        }
    }

    public void RecordFailure(string key, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_attempts.TryGetValue(key, out var attempt) || now - attempt.WindowStart > Window)
            {
                attempt = new Attempt(now, 0, null);
            }

            var failures = attempt.Failures + 1;
            DateTimeOffset? lockedUntil = attempt.LockedUntil;
            var windowStart = attempt.WindowStart;
            if (failures >= Limit)
            {
                lockedUntil = now.Add(Lockout);
                failures = 0;
                windowStart = now;
            }

            _attempts[key] = new Attempt(windowStart, failures, lockedUntil);
        }
    }

    public void RecordSuccess(string key)
    {
        lock (_gate)
        {
            _attempts.Remove(key);
        }
    }

    private sealed record Attempt(DateTimeOffset WindowStart, int Failures, DateTimeOffset? LockedUntil);
}
