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

public static class PinRules
{
    public const int MinimumLength = 6;
    public const string DevelopmentPin = "1234";

    public static bool IsAcceptable(string? pin, bool allowDevelopmentPin)
    {
        if (string.IsNullOrEmpty(pin) || pin.Any(ch => !char.IsDigit(ch)))
        {
            return false;
        }

        if (pin.Length >= MinimumLength)
        {
            return true;
        }

        return allowDevelopmentPin && pin == DevelopmentPin;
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
    public static bool IsHttps(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps;
}

public interface IHostAddressLookup
{
    Task<IReadOnlyList<IPAddress>> LookupAsync(string host, CancellationToken cancellationToken);
}

public sealed class DnsHostAddressLookup : IHostAddressLookup
{
    public async Task<IReadOnlyList<IPAddress>> LookupAsync(string host, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
        return addresses;
    }
}

public static class CoverUrlPolicy
{
    public static bool IsAllowedHttps(string? url, IEnumerable<string>? allowedHosts)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.IdnHost.Length == 0)
        {
            return false;
        }

        var allowed = false;
        foreach (var host in allowedHosts ?? [])
        {
            if (string.Equals(host.Trim(), uri.IdnHost, StringComparison.OrdinalIgnoreCase))
            {
                allowed = true;
                break;
            }
        }

        if (!allowed)
        {
            return false;
        }

        return !IPAddress.TryParse(uri.IdnHost, out var literal) || !LanAddresses.IsBlockedTarget(literal);
    }

    public static bool IsAcceptableForSave(string? coverUrl, IEnumerable<string>? allowedHosts) =>
        string.IsNullOrWhiteSpace(coverUrl) || IsAllowedHttps(coverUrl, allowedHosts);

    public static async Task<bool> ResolvesToPublicHostAsync(
        string url,
        IHostAddressLookup lookup,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (IPAddress.TryParse(uri.IdnHost, out var literal))
        {
            return !LanAddresses.IsBlockedTarget(literal);
        }

        try
        {
            var addresses = await lookup.LookupAsync(uri.IdnHost, cancellationToken);
            return addresses.Count > 0 && addresses.All(address => !LanAddresses.IsBlockedTarget(address));
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            return false;
        }
    }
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

    public static bool IsBlockedTarget(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address)
            || address.Equals(IPAddress.Any)
            || address.Equals(IPAddress.IPv6Any)
            || address.Equals(IPAddress.None)
            || address.Equals(IPAddress.IPv6None)
            || IsLanOrLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            if (bytes[0] == 0 || bytes[0] >= 224)
            {
                return true;
            }

            if (bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
            {
                return true;
            }

            if (bytes[0] == 192 && bytes[1] == 0 && bytes[2] is 0 or 2)
            {
                return true;
            }

            if (bytes[0] == 198 && bytes[1] == 51 && bytes[2] == 100)
            {
                return true;
            }

            if (bytes[0] == 198 && bytes[1] is 18 or 19)
            {
                return true;
            }

            if (bytes[0] == 203 && bytes[1] == 113)
            {
                return true;
            }
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6
            && (address.IsIPv6Multicast || address.IsIPv6SiteLocal);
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
