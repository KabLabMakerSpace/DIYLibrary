using DIYLibrary.Web.Models;
using Dapper;

namespace DIYLibrary.Web.Data;

public interface IBookRepository
{
    Task<Book?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Book>> GetByIdsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Book>> ListAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Book>> FindAllByScanCodeAsync(string code, CancellationToken cancellationToken = default);
    Task<int> CountAsync(CancellationToken cancellationToken = default);
    Task<Book> InsertAsync(Book book, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Book book, CancellationToken cancellationToken = default);
}

public sealed class BookRepository : IBookRepository
{
    private const string Columns = "Id, Isbn, Title, Author, CoverUrl, CopyNumber, Status, AddedAt";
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

    public async Task<IReadOnlyList<Book>> GetByIdsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<Book>(new CommandDefinition(
            $"SELECT {Columns} FROM Books WHERE Id IN @ids",
            new { ids },
            cancellationToken: cancellationToken));
        return rows.ToList();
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
        var digits = new string(trimmed.Where(char.IsAsciiDigit).ToArray());
        var isbnDigits = digits.Length is 10 or 13 ? digits : "";

        // The OR of an equality and a REPLACE() made SQLite scan the shelf.
        // A 10 or 13 digit scan uses the generated IsbnDigits index. Anything
        // else is an exact barcode match.
        var sql = isbnDigits.Length > 0
            ? $"SELECT {Columns} FROM Books WHERE IsbnDigits = @isbnDigits ORDER BY CopyNumber, Id"
            : $"SELECT {Columns} FROM Books WHERE Isbn = @trimmed ORDER BY CopyNumber, Id";

        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<Book>(new CommandDefinition(
            sql,
            new { trimmed, isbnDigits },
            cancellationToken: cancellationToken));
        return rows.ToList();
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
        if (string.IsNullOrWhiteSpace(book.Status))
        {
            book.Status = BookStatus.Available;
        }

        await using var connection = await _db.OpenAsync(cancellationToken);
        book.Id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO Books (Isbn, Title, Author, CoverUrl, CopyNumber, Status, AddedAt)
            VALUES (@Isbn, @Title, @Author, @CoverUrl, @CopyNumber, @Status, @AddedAt);
            SELECT last_insert_rowid();
            """,
            book,
            cancellationToken: cancellationToken));
        return book;
    }

    /// <summary>
    /// Saves the catalog fields a librarian can edit. Status and AddedAt are left alone:
    /// loans own the status, and the added date is history.
    /// </summary>
    public async Task<bool> UpdateAsync(Book book, CancellationToken cancellationToken = default)
    {
        book.Title = book.Title.Trim();
        book.Isbn = BlankToNull(book.Isbn);
        book.Author = BlankToNull(book.Author);
        book.CoverUrl = BlankToNull(book.CoverUrl);

        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE Books
            SET Isbn = @Isbn, Title = @Title, Author = @Author, CoverUrl = @CoverUrl, CopyNumber = @CopyNumber
            WHERE Id = @Id
            """,
            book,
            cancellationToken: cancellationToken));
        return rows == 1;
    }

    private static string? BlankToNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
