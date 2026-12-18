using DIYLibrary.Web.Models;
using Dapper;

namespace DIYLibrary.Web.Data;

public interface IEventRepository
{
    Task AddAsync(string type, long? memberId, long? bookId, string? details, DateTimeOffset timestamp, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LibraryEvent>> ListRecentAsync(int take, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LibraryEvent>> ListRecentByMemberAsync(long memberId, int take, CancellationToken cancellationToken = default);
}

public sealed class EventRepository : IEventRepository
{
    private readonly IDbConnectionFactory _db;

    public EventRepository(IDbConnectionFactory db) => _db = db;

    public async Task AddAsync(
        string type,
        long? memberId,
        long? bookId,
        string? details,
        DateTimeOffset timestamp,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO Events (Timestamp, Type, MemberId, BookId, Details)
            VALUES (@timestamp, @type, @memberId, @bookId, @details)
            """,
            new { timestamp, type, memberId, bookId, details },
            cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<LibraryEvent>> ListRecentAsync(int take, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<LibraryEvent>(new CommandDefinition(
            """
            SELECT Id, Timestamp, Type, MemberId, BookId, Details
            FROM Events
            ORDER BY Id DESC
            LIMIT @take
            """,
            new { take },
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<IReadOnlyList<LibraryEvent>> ListRecentByMemberAsync(long memberId, int take, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<LibraryEvent>(new CommandDefinition(
            """
            SELECT Id, Timestamp, Type, MemberId, BookId, Details
            FROM Events
            WHERE MemberId = @memberId
            ORDER BY Id DESC
            LIMIT @take
            """,
            new { memberId, take },
            cancellationToken: cancellationToken));
        return rows.ToList();
    }
}
