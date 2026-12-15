using System.Globalization;
using System.Security.Claims;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace DIYLibrary.Web.Services;

/// <summary>
/// Builds and checks the admin cookie for a librarian. The cookie carries the member id,
/// and every request confirms that member is still active and still a librarian.
/// </summary>
public static class LibrarianSession
{
    public static ClaimsPrincipal CreatePrincipal(Member librarian)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, librarian.Id.ToString(CultureInfo.InvariantCulture)),
                new Claim(ClaimTypes.Name, librarian.Name),
                new Claim(ClaimTypes.Role, "Librarian")
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);
        return new ClaimsPrincipal(identity);
    }

    public static Task SignInAsync(HttpContext httpContext, Member librarian) =>
        httpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            CreatePrincipal(librarian));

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
        if (member is not { IsActive: true, IsLibrarian: true })
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }
}

/// <summary>
/// Command line: <c>DIYLibrary.Web --add-librarian 0001 "Full Name"</c>. The card barcode can be any code, with or without M-.
/// Flags an existing member as a librarian (and reactivates them), or creates the member when the card is new.
/// </summary>
public sealed class LibrarianCommand
{
    public const string Flag = "--add-librarian";

    private LibrarianCommand(string cardBarcode, string? name)
    {
        CardBarcode = cardBarcode;
        Name = name;
    }

    public string CardBarcode { get; }
    public string? Name { get; }

    public static LibrarianCommand? Parse(string[] args)
    {
        if (args.Length is < 2 or > 3 || !string.Equals(args[0], Flag, StringComparison.Ordinal))
        {
            return null;
        }

        var card = ScanCodes.Normalize(args[1]);
        if (!ScanCodes.IsValidMemberCard(card))
        {
            return null;
        }

        var name = args.Length == 3 ? args[2].Trim() : null;
        return new LibrarianCommand(card, string.IsNullOrEmpty(name) ? null : name);
    }

    public async Task<int> RunAsync(IServiceProvider services, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        var members = services.GetRequiredService<IMemberRepository>();
        var events = services.GetRequiredService<IEventRepository>();
        var time = services.GetRequiredService<TimeProvider>();

        var member = await members.GetByBarcodeAsync(CardBarcode, cancellationToken);
        if (member is null)
        {
            if (Name is null)
            {
                await error.WriteLineAsync($"No member has card {ScanCodes.NormalizeMemberCard(CardBarcode)}. Pass a name to create one: {Flag} {CardBarcode} \"Full Name\"");
                return 1;
            }

            member = await members.InsertAsync(new Member
            {
                Name = Name,
                CardBarcode = CardBarcode,
                IsActive = true,
                IsLibrarian = true,
                CreatedAt = time.GetUtcNow()
            }, cancellationToken);
            await events.AddAsync(LibraryEventType.MemberCreated, member.Id, null, $"Added librarian {member.Name} from the command line.", time.GetUtcNow(), cancellationToken);
            await output.WriteLineAsync($"Added {member.Name} ({member.CardBarcode}) as a librarian.");
            return 0;
        }

        await members.SetLibrarianAsync(member.Id, true, cancellationToken);
        await members.SetActiveAsync(member.Id, true, cancellationToken);
        await events.AddAsync(LibraryEventType.MemberUpdated, member.Id, null, $"Made {member.Name} a librarian from the command line.", time.GetUtcNow(), cancellationToken);
        await output.WriteLineAsync($"{member.Name} ({member.CardBarcode}) is now a librarian.");
        return 0;
    }
}
