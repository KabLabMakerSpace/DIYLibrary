namespace DIYLibrary.Web.Services;

public enum RfidMode
{
    Keyboard,
    Mfrc522,
    Pn532
}

public sealed class LibraryOptions
{
    public const string SectionName = "Library";

    public string DatabasePath { get; set; } = "data/library.db";
    public int LoanDays { get; set; } = 14;
    public int KioskTimeoutSeconds { get; set; } = 30;

    /// <summary>Keyboard, Mfrc522, or Pn532.</summary>
    public string RfidMode { get; set; } = "Keyboard";

    public SmtpOptions Smtp { get; set; } = new();
    public BackupOptions Backup { get; set; } = new();
    public ScheduleOptions Reminder { get; set; } = new();
    public AdminOptions Admin { get; set; } = new();
    public CoverOptions Covers { get; set; } = new();
}

public sealed class SmtpOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string From { get; set; } = "";
    public bool EnableSsl { get; set; } = true;
}

public sealed class BackupOptions
{
    public string TargetDirectory { get; set; } = "data/backups";
    public int HourLocal { get; set; } = 2;
}

public sealed class ScheduleOptions
{
    public int HourLocal { get; set; } = 2;
}

public sealed class CoverOptions
{
    public string[] AllowedHosts { get; set; } = ["covers.openlibrary.org"];
}

public sealed class AdminOptions
{
    /// <summary>
    /// Plaintext PIN. Refused in Production. Development uses it so a kiosk can boot without a precomputed hash.
    /// </summary>
    public string Pin { get; set; } = "";

    public string PinHash { get; set; } = "";
    public bool LanOnly { get; set; } = true;
}

public static class LibraryOptionsValidator
{
    public static void Validate(LibraryOptions options, bool production)
    {
        if (string.IsNullOrWhiteSpace(options.DatabasePath))
        {
            throw new InvalidOperationException("Library:DatabasePath is required.");
        }

        if (options.LoanDays <= 0)
        {
            throw new InvalidOperationException("Library:LoanDays must be a positive number of days.");
        }

        if (options.KioskTimeoutSeconds < 5)
        {
            throw new InvalidOperationException("Library:KioskTimeoutSeconds must be at least 5.");
        }

        if (!Enum.TryParse<RfidMode>(options.RfidMode, ignoreCase: true, out _))
        {
            throw new InvalidOperationException("Library:RfidMode must be Keyboard, Mfrc522, or Pn532.");
        }

        if (options.Backup.HourLocal is < 0 or > 23 || options.Reminder.HourLocal is < 0 or > 23)
        {
            throw new InvalidOperationException("Backup and reminder hours must be between 0 and 23.");
        }

        var hash = options.Admin.PinHash?.Trim() ?? "";
        var pin = options.Admin.Pin ?? "";
        if (production)
        {
            if (pin.Length > 0)
            {
                throw new InvalidOperationException(
                    "Refusing to start in Production with Library:Admin:Pin set. Put a PBKDF2 hash in Library:Admin:PinHash and remove the plaintext PIN.");
            }

            if (!PinHasher.LooksValid(hash))
            {
                throw new InvalidOperationException(
                    "Library:Admin:PinHash is required in Production. Create one with: DIYLibrary.Web --hash-pin <pin>");
            }
        }
        else if (pin.Length > 0 && !PinRules.IsAcceptable(pin, allowDevelopmentPin: true))
        {
            throw new InvalidOperationException(
                "Library:Admin:Pin must be at least 6 digits. Outside Production, the only shorter PIN is the Development sample 1234.");
        }
        else if (pin.Length == 0 && !PinHasher.LooksValid(hash))
        {
            throw new InvalidOperationException(
                "Set Library:Admin:Pin (development) or Library:Admin:PinHash so staff can open the admin area.");
        }
    }
}
