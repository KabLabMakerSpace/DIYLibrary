using System.Security.Claims;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;

namespace DIYLibrary.Web.Services;

/// <summary>
/// Builds the home dashboard from the signed-in principal.
/// A librarian sees the whole library. Any other signed-in member sees only their own
/// loans and activity. A member id supplied by the caller is never used for that member.
/// </summary>
public interface IDashboardService
{
    Task<DashboardViewModel> LoadAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OpenLoanSummary>> OpenLoansAsync(ClaimsPrincipal user, long requestedMemberId, CancellationToken cancellationToken = default);
}

public sealed class DashboardService : IDashboardService
{
    public const int DueSoonDays = 3;
    public const int RecentTake = 12;
    public const int HistoryTake = 12;

    private readonly IMemberRepository _members;
    private readonly IBookRepository _books;
    private readonly ILoanRepository _loans;
    private readonly IEventRepository _events;
    private readonly TimeProvider _time;

    public DashboardService(
        IMemberRepository members,
        IBookRepository books,
        ILoanRepository loans,
        IEventRepository events,
        TimeProvider time)
    {
        _members = members;
        _books = books;
        _loans = loans;
        _events = events;
        _time = time;
    }

    public Task<DashboardViewModel> LoadAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        if (user.IsInRole(LibraryRoles.Librarian))
        {
            return LoadLibraryAsync(cancellationToken);
        }

        var memberId = LibrarianSession.MemberId(user);
        if (user.IsInRole(LibraryRoles.Member) && memberId is long id)
        {
            return LoadMemberAsync(id, cancellationToken);
        }

        return Task.FromResult(new DashboardViewModel());
    }

    public async Task<IReadOnlyList<OpenLoanSummary>> OpenLoansAsync(
        ClaimsPrincipal user,
        long requestedMemberId,
        CancellationToken cancellationToken = default)
    {
        if (user.IsInRole(LibraryRoles.Librarian))
        {
            return await _loans.ListOpenByMemberAsync(requestedMemberId, cancellationToken);
        }

        var memberId = LibrarianSession.MemberId(user);
        if (user.IsInRole(LibraryRoles.Member) && memberId is long id)
        {
            return await _loans.ListOpenByMemberAsync(id, cancellationToken);
        }

        return [];
    }

    private async Task<DashboardViewModel> LoadLibraryAsync(CancellationToken cancellationToken)
    {
        var open = await _loans.ListOpenAsync(cancellationToken);
        var now = _time.GetUtcNow();
        return new DashboardViewModel
        {
            MemberCount = await _members.CountAsync(cancellationToken),
            BookCount = await _books.CountAsync(cancellationToken),
            OpenLoanCount = open.Count,
            OverdueCount = open.Count(loan => loan.IsOverdue(now)),
            RecentEvents = await _events.ListRecentAsync(RecentTake, cancellationToken)
        };
    }

    private async Task<DashboardViewModel> LoadMemberAsync(long memberId, CancellationToken cancellationToken)
    {
        var member = await _members.GetByIdAsync(memberId, cancellationToken);
        if (member is not { IsActive: true })
        {
            return new DashboardViewModel { IsPersonal = true };
        }

        var now = _time.GetUtcNow();
        var dueSoonUntil = now.AddDays(DueSoonDays);
        var open = await _loans.ListOpenByMemberAsync(memberId, cancellationToken);
        var overdue = open.Where(loan => loan.IsOverdue(now)).ToList();
        var dueSoon = open.Where(loan => !loan.IsOverdue(now) && loan.DueAt <= dueSoonUntil).ToList();
        return new DashboardViewModel
        {
            IsPersonal = true,
            MemberName = member.Name,
            GeneratedAt = now,
            DueSoonUntil = dueSoonUntil,
            DueSoonDays = DueSoonDays,
            OpenLoanCount = open.Count,
            DueSoonCount = dueSoon.Count,
            OverdueCount = overdue.Count,
            CurrentLoans = open,
            DueSoonLoans = dueSoon,
            OverdueLoans = overdue,
            History = await _loans.ListHistoryByMemberAsync(memberId, HistoryTake, cancellationToken),
            RecentEvents = await _events.ListRecentByMemberAsync(memberId, RecentTake, cancellationToken)
        };
    }
}
