using System.Globalization;
using System.Security.Claims;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace DIYLibrary.Web.Services;

public static class LibraryRoles
{
    public const string Librarian = "Librarian";
    public const string Member = "Member";
}

/// <summary>
/// Builds and checks the sign-in cookie. The cookie carries the member id.
/// A librarian sign-in ends if that member is inactive or loses the librarian flag.
/// A member sign-in ends if that member is inactive, and it never becomes a librarian sign-in.
/// </summary>
public static class LibrarianSession
{
    public static ClaimsPrincipal CreatePrincipal(Member librarian)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, librarian.Id.ToString(CultureInfo.InvariantCulture)),
                new Claim(ClaimTypes.Name, librarian.Name),
                new Claim(ClaimTypes.Role, LibraryRoles.Librarian)
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);
        return new ClaimsPrincipal(identity);
    }

    public static ClaimsPrincipal CreateMemberPrincipal(Member member)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, member.Id.ToString(CultureInfo.InvariantCulture)),
                new Claim(ClaimTypes.Name, member.Name),
                new Claim(ClaimTypes.Role, LibraryRoles.Member)
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);
        return new ClaimsPrincipal(identity);
    }

    public static Task SignInAsync(HttpContext httpContext, Member librarian) =>
        httpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            CreatePrincipal(librarian));

    public static Task SignInMemberAsync(HttpContext httpContext, Member member) =>
        httpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            CreateMemberPrincipal(member));

    public static long? MemberId(ClaimsPrincipal? principal)
    {
        var value = principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var id = MemberId(context.Principal);
        var members = context.HttpContext.RequestServices.GetRequiredService<IMemberRepository>();
        var member = id is { } memberId
            ? await members.GetByIdAsync(memberId, context.HttpContext.RequestAborted)
            : null;
        if (member is not { IsActive: true })
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        // Librarian access is rechecked every request. Losing the flag signs that person out
        // instead of leaving them in the librarian area. A member cookie stays a member cookie.
        if (context.Principal?.IsInRole(LibraryRoles.Librarian) == true)
        {
            if (!member.IsLibrarian)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }

            return;
        }

        if (context.Principal?.IsInRole(LibraryRoles.Member) != true)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }
}

/// <summary>
/// Command line: <c>DIYLibrary.Web --add-librarian 0001 "Full Name"</c>. The badge barcode can be any code, with or without M-.
/// Flags an existing member as a librarian (and reactivates them), or creates the member when the badge is new.
/// </summary>
public sealed class LibrarianCommand
{
    public const string Flag = "--add-librarian";

    private LibrarianCommand(string badgeBarcode, string? name)
    {
        BadgeBarcode = badgeBarcode;
        Name = name;
    }

    public string BadgeBarcode { get; }
    public string? Name { get; }

    public static LibrarianCommand? Parse(string[] args)
    {
        if (args.Length is < 2 or > 3 || !string.Equals(args[0], Flag, StringComparison.Ordinal))
        {
            return null;
        }

        var badge = ScanCodes.Normalize(args[1]);
        if (!ScanCodes.IsValidMemberBadge(badge))
        {
            return null;
        }

        var name = args.Length == 3 ? args[2].Trim() : null;
        return new LibrarianCommand(badge, string.IsNullOrEmpty(name) ? null : name);
    }

    public async Task<int> RunAsync(IServiceProvider services, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        var members = services.GetRequiredService<IMemberRepository>();
        var events = services.GetRequiredService<IEventRepository>();
        var time = services.GetRequiredService<TimeProvider>();

        var member = await members.GetByBadgeAsync(BadgeBarcode, cancellationToken);
        if (member is null)
        {
            if (Name is null)
            {
                await error.WriteLineAsync($"No member has badge {ScanCodes.NormalizeMemberBadge(BadgeBarcode)}. Pass a name to create one: {Flag} {BadgeBarcode} \"Full Name\"");
                return 1;
            }

            member = await members.InsertAsync(new Member
            {
                Name = Name,
                BadgeBarcode = BadgeBarcode,
                IsActive = true,
                IsLibrarian = true,
                CreatedAt = time.GetUtcNow()
            }, cancellationToken);
            await events.AddAsync(LibraryEventType.MemberCreated, member.Id, null, $"Added librarian {member.Name} from the command line.", time.GetUtcNow(), cancellationToken);
            await output.WriteLineAsync($"Added {member.Name} ({member.BadgeBarcode}) as a librarian.");
            return 0;
        }

        await members.SetLibrarianAsync(member.Id, true, cancellationToken);
        await members.SetActiveAsync(member.Id, true, cancellationToken);
        await events.AddAsync(LibraryEventType.MemberUpdated, member.Id, null, $"Made {member.Name} a librarian from the command line.", time.GetUtcNow(), cancellationToken);
        await output.WriteLineAsync($"{member.Name} ({member.BadgeBarcode}) is now a librarian.");
        return 0;
    }
}
