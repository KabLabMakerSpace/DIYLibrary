using DIYLibrary.Web.Models;
using Dapper;

namespace DIYLibrary.Web.Data;

public interface IBookRepository
{
    Task<Book?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Book>> ListAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Book>> FindAllByScanCodeAsync(string code, CancellationToken cancellationToken = default);
    Task<Book?> FindLibrarianCredentialByRfidAsync(string rfid, CancellationToken cancellationToken = default);
    Task<int> CountAsync(CancellationToken cancellationToken = default);
    Task<Book> InsertAsync(Book book, CancellationToken cancellationToken = default);
    Task SetLibrarianMemberAsync(long id, long? librarianMemberId, CancellationToken cancellationToken = default);
}

public sealed class BookRepository : IBookRepository
{
    private const string Columns = "Id, Isbn, Title, Author, CoverUrl, CopyNumber, RfidTagId, Status, AddedAt, LibrarianMemberId";
    private readonly IDbConnectionFactory _db;

    public BookRepository(IDbConnectionFactory db) => _db = db;

    public async Task<Book?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Book>(new CommandDefinition(
            $"SELECT {Columns} FROM Books WHERE Id = @id",
            new { id },
            cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<Book>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<Book>(new CommandDefinition(
            $"SELECT {Columns} FROM Books ORDER BY Title COLLATE NOCASE, CopyNumber, Id",
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<IReadOnlyList<Book>> FindAllByScanCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var trimmed = code.Trim();
        var upper = trimmed.ToUpperInvariant();
        var digits = new string(trimmed.Where(char.IsAsciiDigit).ToArray());
        var isbnDigits = digits.Length is 10 or 13 ? digits : "";

        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<Book>(new CommandDefinition(
            $"""
            SELECT {Columns}
            FROM Books
            WHERE UPPER(IFNULL(RfidTagId, '')) = @upper
               OR Isbn = @trimmed
               OR (@isbnDigits <> '' AND REPLACE(REPLACE(IFNULL(Isbn, ''), '-', ''), ' ', '') = @isbnDigits)
            ORDER BY CopyNumber, Id
            """,
            new { upper, trimmed, isbnDigits },
            cancellationToken: cancellationToken));
        return rows.ToList();
    }

    public async Task<Book?> FindLibrarianCredentialByRfidAsync(string rfid, CancellationToken cancellationToken = default)
    {
        var upper = rfid.Trim().ToUpperInvariant();
        if (upper.Length == 0)
        {
            return null;
        }

        await using var connection = await _db.OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Book>(new CommandDefinition(
            $"""
            SELECT {Columns}
            FROM Books
            WHERE UPPER(IFNULL(RfidTagId, '')) = @upper
              AND LibrarianMemberId IS NOT NULL
            """,
            new { upper },
            cancellationToken: cancellationToken));
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM Books",
            cancellationToken: cancellationToken));
    }

    public async Task<Book> InsertAsync(Book book, CancellationToken cancellationToken = default)
    {
        book.Isbn = BlankToNull(book.Isbn);
        book.Author = BlankToNull(book.Author);
        book.CoverUrl = BlankToNull(book.CoverUrl);
        book.RfidTagId = BlankToNull(book.RfidTagId)?.ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(book.Status))
        {
            book.Status = BookStatus.Available;
        }

        await using var connection = await _db.OpenAsync(cancellationToken);
        book.Id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO Books (Isbn, Title, Author, CoverUrl, CopyNumber, RfidTagId, Status, AddedAt, LibrarianMemberId)
            VALUES (@Isbn, @Title, @Author, @CoverUrl, @CopyNumber, @RfidTagId, @Status, @AddedAt, @LibrarianMemberId);
            SELECT last_insert_rowid();
            """,
            book,
            cancellationToken: cancellationToken));
        return book;
    }

    public async Task SetLibrarianMemberAsync(long id, long? librarianMemberId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE Books SET LibrarianMemberId = @librarianMemberId WHERE Id = @id",
            new { id, librarianMemberId },
            cancellationToken: cancellationToken));
    }

    private static string? BlankToNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
