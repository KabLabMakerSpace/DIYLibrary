using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Dapper;

namespace DIYLibrary.Web.Data;

public interface IMemberRepository
{
    Task<Member?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<Member?> GetByBadgeAsync(string barcode, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Member>> ListAsync(CancellationToken cancellationToken = default);
    Task<int> CountAsync(CancellationToken cancellationToken = default);
    Task<Member> InsertAsync(Member member, CancellationToken cancellationToken = default);
    /// <summary>Saves the name, badge barcode, email, phone and librarian flag of an existing member. Returns false when the member does not exist.</summary>
    Task<bool> UpdateAsync(Member member, CancellationToken cancellationToken = default);
    Task SetActiveAsync(long id, bool isActive, CancellationToken cancellationToken = default);
    Task SetLibrarianAsync(long id, bool isLibrarian, CancellationToken cancellationToken = default);
    Task<int> CountActiveLibrariansAsync(CancellationToken cancellationToken = default);
}

public sealed class MemberRepository : IMemberRepository
{
    private const string Columns = "Id, Name, BadgeBarcode, Email, Phone, IsActive, IsLibrarian, CreatedAt";
    private readonly IDbConnectionFactory _db;

    public MemberRepository(IDbConnectionFactory db) => _db = db;

    public async Task<Member?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Member>(new CommandDefinition(
            $"SELECT {Columns} FROM Members WHERE Id = @id",
            new { id },
            cancellationToken: cancellationToken));
    }

    public async Task<Member?> GetByBadgeAsync(string barcode, CancellationToken cancellationToken = default)
    {
        var normalized = ScanCodes.NormalizeMemberBadge(barcode);
        await using var connection = await _db.OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Member>(new CommandDefinition(
            $"SELECT {Columns} FROM Members WHERE BadgeBarcode = @normalized",
            new { normalized },
            cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<Member>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<Member>(new CommandDefinition(
            $"SELECT {Columns} FROM Members ORDER BY Name COLLATE NOCASE, Id",
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM Members",
            cancellationToken: cancellationToken));
    }

    public async Task<Member> InsertAsync(Member member, CancellationToken cancellationToken = default)
    {
        member.BadgeBarcode = ScanCodes.NormalizeMemberBadge(member.BadgeBarcode);
        member.Email = BlankToNull(member.Email);
        member.Phone = BlankToNull(member.Phone);
        await using var connection = await _db.OpenAsync(cancellationToken);
        member.Id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO Members (Name, BadgeBarcode, Email, Phone, IsActive, IsLibrarian, CreatedAt)
            VALUES (@Name, @BadgeBarcode, @Email, @Phone, @IsActive, @IsLibrarian, @CreatedAt);
            SELECT last_insert_rowid();
            """,
            member,
            cancellationToken: cancellationToken));
        return member;
    }

    public async Task<bool> UpdateAsync(Member member, CancellationToken cancellationToken = default)
    {
        member.BadgeBarcode = ScanCodes.NormalizeMemberBadge(member.BadgeBarcode);
        member.Email = BlankToNull(member.Email);
        member.Phone = BlankToNull(member.Phone);
        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE Members
            SET Name = @Name, BadgeBarcode = @BadgeBarcode, Email = @Email, Phone = @Phone, IsLibrarian = @IsLibrarian
            WHERE Id = @Id
            """,
            member,
            cancellationToken: cancellationToken));
        return rows > 0;
    }

    public async Task SetActiveAsync(long id, bool isActive, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE Members SET IsActive = @isActive WHERE Id = @id",
            new { id, isActive },
            cancellationToken: cancellationToken));
    }

    public async Task SetLibrarianAsync(long id, bool isLibrarian, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE Members SET IsLibrarian = @isLibrarian WHERE Id = @id",
            new { id, isLibrarian },
            cancellationToken: cancellationToken));
    }

    public async Task<int> CountActiveLibrariansAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM Members WHERE IsLibrarian = 1 AND IsActive = 1",
            cancellationToken: cancellationToken));
    }

    private static string? BlankToNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
