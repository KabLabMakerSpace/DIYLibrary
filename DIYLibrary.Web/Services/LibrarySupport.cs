using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Data.Sqlite;

namespace DIYLibrary.Web.Services;

public static class ScanCodes
{
    /// <summary>
    /// The prefix older membership badges were printed with. It is optional now:
    /// a badge barcode can be any code, and a scan is matched against the Members table.
    /// A scan that does start with M- is still always treated as a membership badge.
    /// </summary>
    public const string MemberPrefix = "M-";

    public const int MaxMemberBadgeLength = 64;

    public static string Normalize(string? code) => (code ?? "").Trim();

    /// <summary>True when the code carries the old M- prefix, so it can only be a membership badge.</summary>
    public static bool IsMemberBadge(string code) =>
        code.StartsWith(MemberPrefix, StringComparison.OrdinalIgnoreCase)
        && code.Length > MemberPrefix.Length;

    /// <summary>
    /// A membership badge barcode is any code of 1 to 64 characters with no spaces in it.
    /// The M- prefix is allowed but not required.
    /// </summary>
    public static bool IsValidMemberBadge(string? code)
    {
        var normalized = Normalize(code);
        return normalized.Length is > 0 and <= MaxMemberBadgeLength
            && !normalized.Any(char.IsWhiteSpace);
    }

    public static string NormalizeMemberBadge(string code) => Normalize(code).ToUpperInvariant();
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
    public static bool IsAllowedHttps(string? url, IEnumerable<string>? allowedHosts) =>
        IsAllowedFetch(url, allowedHosts, allowImageCdnHosts: false);

    // A saved cover URL must be on the allow list. Google Books image responses may
    // redirect to books.googleusercontent.com. Those hops are not saved cover URLs.
    public static bool IsAllowedFetch(string? url, IEnumerable<string>? allowedHosts, bool allowImageCdnHosts)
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

        var allowed = HostIsListed(uri.IdnHost, allowedHosts)
            || (allowImageCdnHosts && IsGoogleImageCdnHost(uri.IdnHost));
        if (!allowed)
        {
            return false;
        }

        return !IPAddress.TryParse(uri.IdnHost, out var literal) || !LanAddresses.IsBlockedTarget(literal);
    }

    private static bool IsGoogleImageCdnHost(string host) =>
        string.Equals(host, "googleusercontent.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".googleusercontent.com", StringComparison.OrdinalIgnoreCase);

    private static bool HostIsListed(string host, IEnumerable<string>? allowedHosts)
    {
        foreach (var allowed in allowedHosts ?? [])
        {
            if (string.Equals(allowed.Trim(), host, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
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
    public const string LibrarianReturnUrl = "kiosk.librarianReturnUrl";
}

public sealed class KioskUndo
{
    public string Action { get; set; } = "";
    public long LoanId { get; set; }
    public List<long> LoanIds { get; set; } = [];
}
