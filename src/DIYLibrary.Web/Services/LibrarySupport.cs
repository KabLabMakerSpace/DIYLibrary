using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace DIYLibrary.Web.Services;

public static class PinHasher
{
    private const int Iterations = 100_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    public static string Hash(string pin)
    {
        ArgumentException.ThrowIfNullOrEmpty(pin);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iterations, HashAlgorithmName.SHA256, HashBytes);
        return $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool LooksValid(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return false;
        }

        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256")
        {
            return false;
        }

        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations) || iterations < 10_000)
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var hash = Convert.FromBase64String(parts[3]);
            return salt.Length >= 8 && hash.Length >= 16;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static bool Verify(string pin, string? stored)
    {
        if (string.IsNullOrEmpty(pin) || !LooksValid(stored))
        {
            return false;
        }

        var parts = stored!.Split('$');
        var iterations = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(pin, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

public static class ScanCodes
{
    public const string MemberPrefix = "M-";

    public static string Normalize(string? code) => (code ?? "").Trim();

    public static bool IsMemberCard(string code) =>
        code.StartsWith(MemberPrefix, StringComparison.OrdinalIgnoreCase)
        && code.Length > MemberPrefix.Length;

    public static string NormalizeMemberCard(string code) => Normalize(code).ToUpperInvariant();
}

public static class LibraryClock
{
    public static string DueLabel(DateTimeOffset due) =>
        due.ToLocalTime().ToString("dddd, MMM d", CultureInfo.InvariantCulture);
}

public static class LocalSchedule
{
    public static TimeSpan DelayUntilHour(TimeProvider time, int hour)
    {
        var now = time.GetLocalNow();
        var next = new DateTimeOffset(now.Year, now.Month, now.Day, hour, 0, 0, now.Offset);
        if (now >= next && now < next.AddMinutes(1))
        {
            return TimeSpan.Zero;
        }

        if (next <= now)
        {
            next = next.AddDays(1);
        }

        var delay = next - now;
        return delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
    }
}

public static class SqliteErrors
{
    public static bool IsConstraint(Exception exception) =>
        exception is SqliteException sqlite && sqlite.SqliteErrorCode == 19;
}

public static class CoverUrls
{
    public static bool IsHttp(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
}

public static class LanAddresses
{
    public static bool IsLanOrLoopback(IPAddress? address)
    {
        if (address is null)
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            if (bytes[0] == 10)
            {
                return true;
            }

            if (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
            {
                return true;
            }

            if (bytes[0] == 192 && bytes[1] == 168)
            {
                return true;
            }

            if (bytes[0] == 169 && bytes[1] == 254)
            {
                return true;
            }

            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal)
            {
                return true;
            }

            var bytes = address.GetAddressBytes();
            return (bytes[0] & 0xFE) == 0xFC;
        }

        return false;
    }
}

public static class KioskSession
{
    public const string MemberId = "kiosk.memberId";
    public const string Undo = "kiosk.undo";
    public const string LastCode = "kiosk.lastCode";
    public const string LastCodeAt = "kiosk.lastCodeAt";
    public const string Heartbeat = "kiosk.heartbeat";
    public const string Bag = "kiosk.bag";
}

public sealed class KioskUndo
{
    public string Action { get; set; } = "";
    public long LoanId { get; set; }
    public List<long> LoanIds { get; set; } = [];
}
