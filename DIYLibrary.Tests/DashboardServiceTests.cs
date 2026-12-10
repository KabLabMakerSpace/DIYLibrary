using System.Security.Claims;
using DIYLibrary.Tests.Support;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;

namespace DIYLibrary.Tests;

public sealed class DashboardServiceTests
{
    [Fact]
    public async Task Member_dashboard_counts_lists_and_activity_are_only_that_member()
    {
        using var library = new TestLibrary();
        var ada = await library.AddMemberAsync("Ada Lovelace", "M-1001");
        var grace = await library.AddMemberAsync("Grace Hopper", "M-1002", librarian: true);
        var now = library.Clock.GetUtcNow();
        var soonUntil = now.AddDays(DashboardService.DueSoonDays);

        var overdue = await library.AddBookAsync("Ada Overdue");
        var soon = await library.AddBookAsync("Ada Soon");
        var boundary = await library.AddBookAsync("Ada Boundary");
        var later = await library.AddBookAsync("Ada Later");
        var olderReturn = await library.AddBookAsync("Ada Old Return");
        var newerReturn = await library.AddBookAsync("Ada New Return");
        var graceOpen = await library.AddBookAsync("Grace Open");
        var graceHistory = await library.AddBookAsync("Grace History");

        await BorrowAsync(library, overdue, ada, now.AddDays(-1));
        await BorrowAsync(library, soon, ada, now.AddDays(1));
        await BorrowAsync(library, boundary, ada, soonUntil);
        await BorrowAsync(library, later, ada, soonUntil.AddMinutes(1));
        var oldLoan = await BorrowAsync(library, olderReturn, ada, now.AddDays(-10));
        var newLoan = await BorrowAsync(library, newerReturn, ada, now.AddDays(-8));
        await library.LoanRepository.ReturnAsync(oldLoan, now.AddDays(-5), LibraryEventType.Return, $"Returned \"{olderReturn.Title}\".", default);
        await library.LoanRepository.ReturnAsync(newLoan, now.AddDays(-1), LibraryEventType.Return, $"Returned \"{newerReturn.Title}\".", default);
        await BorrowAsync(library, graceOpen, grace, now.AddDays(10));
        var graceLoan = await BorrowAsync(library, graceHistory, grace, now.AddDays(-4));
        await library.LoanRepository.ReturnAsync(graceLoan, now.AddDays(-1), LibraryEventType.Return, $"Returned \"{graceHistory.Title}\".", default);

        var events = new EventRepository(library.Db);
        await events.AddAsync(LibraryEventType.HostReboot, grace.Id, null, "Library-wide shelf check", now, default);
        var dashboard = new DashboardService(library.Members, library.Books, library.LoanRepository, events, library.Clock);

        var personal = await dashboard.LoadAsync(LibrarianSession.CreateMemberPrincipal(ada));

        Assert.True(personal.IsPersonal);
        Assert.Equal(ada.Name, personal.MemberName);
        Assert.Equal(0, personal.MemberCount);
        Assert.Equal(0, personal.BookCount);
        Assert.Equal(4, personal.OpenLoanCount);
        Assert.Equal(2, personal.DueSoonCount);
        Assert.Equal(1, personal.OverdueCount);
        Assert.Equal(personal.CurrentLoans.Count, personal.OpenLoanCount);
        Assert.All(personal.CurrentLoans, loan => Assert.Equal(ada.Id, loan.MemberId));
        Assert.Contains(personal.OverdueLoans, loan => loan.Title == overdue.Title);
        Assert.Contains(personal.DueSoonLoans, loan => loan.Title == soon.Title);
        Assert.Contains(personal.DueSoonLoans, loan => loan.Title == boundary.Title);
        Assert.DoesNotContain(personal.DueSoonLoans, loan => loan.Title == later.Title);
        Assert.DoesNotContain(personal.DueSoonLoans, loan => loan.Title == overdue.Title);
        Assert.DoesNotContain(personal.CurrentLoans, loan => loan.Title == graceOpen.Title);
        Assert.Equal([newerReturn.Title, olderReturn.Title], personal.History.Select(item => item.Title).ToArray());
        Assert.All(personal.History, item => Assert.Equal(ada.Id, item.MemberId));
        Assert.DoesNotContain(personal.History, item => item.Title == graceHistory.Title);
        Assert.Equal(8, personal.RecentEvents.Count);
        Assert.All(personal.RecentEvents, item => Assert.Equal(ada.Id, item.MemberId));
        Assert.DoesNotContain(personal.RecentEvents, item => item.Details != null && item.Details.Contains("shelf check", StringComparison.Ordinal));
        Assert.DoesNotContain(personal.RecentEvents, item => item.Details != null && item.Details.Contains(graceOpen.Title, StringComparison.Ordinal));

        var forged = await dashboard.OpenLoansAsync(LibrarianSession.CreateMemberPrincipal(ada), grace.Id);
        Assert.All(forged, loan => Assert.Equal(ada.Id, loan.MemberId));
        Assert.DoesNotContain(forged, loan => loan.Title == graceOpen.Title);
        Assert.Contains(forged, loan => loan.Title == overdue.Title);

        var wide = await dashboard.LoadAsync(LibrarianSession.CreatePrincipal(grace));
        Assert.False(wide.IsPersonal);
        Assert.Equal(2, wide.MemberCount);
        Assert.Equal(8, wide.BookCount);
        Assert.Equal(5, wide.OpenLoanCount);
        Assert.Equal(1, wide.OverdueCount);
        Assert.Empty(wide.CurrentLoans);
        Assert.Empty(wide.History);
        Assert.Contains(wide.RecentEvents, item => item.Details != null && item.Details.Contains("shelf check", StringComparison.Ordinal));
        Assert.Contains(wide.RecentEvents, item => item.Details != null && item.Details.Contains(graceOpen.Title, StringComparison.Ordinal));
        Assert.Contains(wide.RecentEvents, item => item.Details != null && item.Details.Contains(overdue.Title, StringComparison.Ordinal));

        var graceLoans = await dashboard.OpenLoansAsync(LibrarianSession.CreatePrincipal(grace), grace.Id);
        Assert.Single(graceLoans);
        Assert.Equal(graceOpen.Title, graceLoans[0].Title);
        var adaLoans = await dashboard.OpenLoansAsync(LibrarianSession.CreatePrincipal(grace), ada.Id);
        Assert.Equal(4, adaLoans.Count);
        Assert.All(adaLoans, loan => Assert.Equal(ada.Id, loan.MemberId));

        var stranger = await dashboard.LoadAsync(new ClaimsPrincipal(new ClaimsIdentity()));
        Assert.Equal(0, stranger.MemberCount);
        Assert.Equal(0, stranger.BookCount);
        Assert.Equal(0, stranger.OpenLoanCount);
        Assert.Empty(stranger.RecentEvents);
        Assert.Empty(await dashboard.OpenLoansAsync(new ClaimsPrincipal(new ClaimsIdentity()), ada.Id));

        await library.Members.SetActiveAsync(ada.Id, false);
        var hidden = await dashboard.LoadAsync(LibrarianSession.CreateMemberPrincipal(ada));
        Assert.True(hidden.IsPersonal);
        Assert.Equal(0, hidden.OpenLoanCount);
        Assert.Empty(hidden.CurrentLoans);
        Assert.Empty(hidden.History);
        Assert.Empty(hidden.RecentEvents);
    }

    private static Task<Loan> BorrowAsync(TestLibrary library, Book book, Member member, DateTimeOffset due) =>
        library.LoanRepository.CheckoutAsync(
            book.Id,
            member.Id,
            due.AddDays(-14),
            due,
            $"Borrowed \"{book.Title}\".",
            default);
}
