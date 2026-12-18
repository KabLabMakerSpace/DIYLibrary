using DIYLibrary.Web.Models;
using Dapper;

namespace DIYLibrary.Web.Data;

public interface ILoanRepository
{
    Task<Loan?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<Loan?> GetOpenByBookIdAsync(long bookId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Loan>> ListOpenByBookIdsAsync(IReadOnlyCollection<long> bookIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OpenLoanSummary>> ListOpenAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OpenLoanSummary>> ListOpenByMemberAsync(long memberId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ReturnedLoanSummary>> ListHistoryByMemberAsync(long memberId, int take, CancellationToken cancellationToken = default);
    Task<Loan> CheckoutAsync(long bookId, long memberId, DateTimeOffset checkedOutAt, DateTimeOffset dueAt, string eventDetails, CancellationToken cancellationToken = default);
    Task ReturnAsync(Loan loan, DateTimeOffset returnedAt, string eventType, string eventDetails, CancellationToken cancellationToken = default);
    Task UndoCheckoutAsync(Loan loan, string eventDetails, DateTimeOffset timestamp, CancellationToken cancellationToken = default);
    Task UndoReturnAsync(Loan loan, string eventDetails, DateTimeOffset timestamp, CancellationToken cancellationToken = default);
}

public sealed class LoanRepository : ILoanRepository
{
    private const string SummarySql = """
        SELECT
            l.Id AS LoanId,
            l.BookId,
            l.MemberId,
            b.Title,
            b.Author,
            b.CoverUrl,
            b.Isbn,
            m.Name AS MemberName,
            l.CheckedOutAt,
            l.DueAt
        FROM Loans l
        INNER JOIN Books b ON b.Id = l.BookId
        INNER JOIN Members m ON m.Id = l.MemberId
        WHERE l.ReturnedAt IS NULL
        """;

    private readonly IDbConnectionFactory _db;

    public LoanRepository(IDbConnectionFactory db) => _db = db;

    public async Task<Loan?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Loan>(new CommandDefinition(
            "SELECT Id, BookId, MemberId, CheckedOutAt, DueAt, ReturnedAt FROM Loans WHERE Id = @id",
            new { id },
            cancellationToken: cancellationToken));
    }

    public async Task<Loan?> GetOpenByBookIdAsync(long bookId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Loan>(new CommandDefinition(
            """
            SELECT Id, BookId, MemberId, CheckedOutAt, DueAt, ReturnedAt
            FROM Loans
            WHERE BookId = @bookId AND ReturnedAt IS NULL
            """,
            new { bookId },
            cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<Loan>> ListOpenByBookIdsAsync(IReadOnlyCollection<long> bookIds, CancellationToken cancellationToken = default)
    {
        if (bookIds.Count == 0)
        {
            return [];
        }

        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<Loan>(new CommandDefinition(
            """
            SELECT Id, BookId, MemberId, CheckedOutAt, DueAt, ReturnedAt
            FROM Loans
            WHERE ReturnedAt IS NULL AND BookId IN @bookIds
            """,
            new { bookIds },
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<IReadOnlyList<OpenLoanSummary>> ListOpenAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<OpenLoanSummary>(new CommandDefinition(
            SummarySql + " ORDER BY l.DueAt, b.Title",
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<IReadOnlyList<OpenLoanSummary>> ListOpenByMemberAsync(long memberId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<OpenLoanSummary>(new CommandDefinition(
            SummarySql + " AND l.MemberId = @memberId ORDER BY l.DueAt, b.Title",
            new { memberId },
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<IReadOnlyList<ReturnedLoanSummary>> ListHistoryByMemberAsync(long memberId, int take, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<ReturnedLoanSummary>(new CommandDefinition(
            """
            SELECT
                l.Id AS LoanId,
                l.BookId,
                l.MemberId,
                b.Title,
                b.Author,
                m.Name AS MemberName,
                l.CheckedOutAt,
                l.DueAt,
                l.ReturnedAt
            FROM Loans l
            INNER JOIN Books b ON b.Id = l.BookId
            INNER JOIN Members m ON m.Id = l.MemberId
            WHERE l.ReturnedAt IS NOT NULL AND l.MemberId = @memberId
            ORDER BY l.ReturnedAt DESC, l.Id DESC
            LIMIT @take
            """,
            new { memberId, take },
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<Loan> CheckoutAsync(
        long bookId,
        long memberId,
        DateTimeOffset checkedOutAt,
        DateTimeOffset dueAt,
        string eventDetails,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var loanId = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO Loans (BookId, MemberId, CheckedOutAt, DueAt, ReturnedAt)
            VALUES (@bookId, @memberId, @checkedOutAt, @dueAt, NULL);
            SELECT last_insert_rowid();
            """,
            new { bookId, memberId, checkedOutAt, dueAt },
            transaction,
            cancellationToken: cancellationToken));
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE Books SET Status = @status WHERE Id = @bookId",
            new { bookId, status = BookStatus.OnLoan },
            transaction,
            cancellationToken: cancellationToken));
        await InsertEventAsync(connection, transaction, checkedOutAt, LibraryEventType.Checkout, memberId, bookId, eventDetails, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new Loan
        {
            Id = loanId,
            BookId = bookId,
            MemberId = memberId,
            CheckedOutAt = checkedOutAt,
            DueAt = dueAt
        };
    }

    public async Task ReturnAsync(
        Loan loan,
        DateTimeOffset returnedAt,
        string eventType,
        string eventDetails,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var updated = await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE Loans
            SET ReturnedAt = @returnedAt
            WHERE Id = @Id AND ReturnedAt IS NULL
            """,
            new { loan.Id, returnedAt },
            transaction,
            cancellationToken: cancellationToken));
        if (updated != 1)
        {
            throw new InvalidOperationException("That loan is not open.");
        }

        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE Books SET Status = @status WHERE Id = @bookId",
            new { bookId = loan.BookId, status = BookStatus.Available },
            transaction,
            cancellationToken: cancellationToken));
        await InsertEventAsync(connection, transaction, returnedAt, eventType, loan.MemberId, loan.BookId, eventDetails, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task UndoCheckoutAsync(Loan loan, string eventDetails, DateTimeOffset timestamp, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var deleted = await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM Loans WHERE Id = @Id AND MemberId = @MemberId AND ReturnedAt IS NULL",
            new { loan.Id, loan.MemberId },
            transaction,
            cancellationToken: cancellationToken));
        if (deleted != 1)
        {
            throw new InvalidOperationException("That checkout can no longer be undone.");
        }

        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE Books SET Status = @status WHERE Id = @bookId",
            new { bookId = loan.BookId, status = BookStatus.Available },
            transaction,
            cancellationToken: cancellationToken));
        await InsertEventAsync(connection, transaction, timestamp, LibraryEventType.UndoCheckout, loan.MemberId, loan.BookId, eventDetails, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task UndoReturnAsync(Loan loan, string eventDetails, DateTimeOffset timestamp, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var updated = await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE Loans
            SET ReturnedAt = NULL
            WHERE Id = @Id AND MemberId = @MemberId AND ReturnedAt IS NOT NULL
            """,
            new { loan.Id, loan.MemberId },
            transaction,
            cancellationToken: cancellationToken));
        if (updated != 1)
        {
            throw new InvalidOperationException("That return can no longer be undone.");
        }

        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE Books SET Status = @status WHERE Id = @bookId",
            new { bookId = loan.BookId, status = BookStatus.OnLoan },
            transaction,
            cancellationToken: cancellationToken));
        await InsertEventAsync(connection, transaction, timestamp, LibraryEventType.UndoReturn, loan.MemberId, loan.BookId, eventDetails, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static Task InsertEventAsync(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        System.Data.Common.DbTransaction transaction,
        DateTimeOffset timestamp,
        string type,
        long? memberId,
        long? bookId,
        string? details,
        CancellationToken cancellationToken)
    {
        return connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO Events (Timestamp, Type, MemberId, BookId, Details)
            VALUES (@timestamp, @type, @memberId, @bookId, @details)
            """,
            new { timestamp, type, memberId, bookId, details },
            transaction,
            cancellationToken: cancellationToken));
    }
}
