using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Dapper;

namespace DIYLibrary.Web.Data;

public interface IBookRepository
{
    Task<Book?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Book>> ListAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Book>> FindAllByScanCodeAsync(string code, CancellationToken cancellationToken = default);
    Task<int> CountAsync(CancellationToken cancellationToken = default);
    Task<Book> InsertAsync(Book book, CancellationToken cancellationToken = default);
    Task UpdateIsbnAsync(long id, string isbn, CancellationToken cancellationToken = default);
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
        var exact = (code ?? "").Trim().ToUpperInvariant();
        var isbnKeys = IsbnCodes.EquivalentIsbns(code);
        if (exact.Length == 0 && isbnKeys.Count == 0)
        {
            return [];
        }

        var sql = isbnKeys.Count == 0
            ? $"""
              SELECT {Columns}
              FROM Books
              WHERE UPPER(TRIM(IFNULL(Isbn, ''))) = @exact
              ORDER BY CopyNumber, Id
              """
            : $"""
              SELECT {Columns}
              FROM Books
              WHERE UPPER(TRIM(IFNULL(Isbn, ''))) = @exact
                 OR UPPER(REPLACE(REPLACE(TRIM(IFNULL(Isbn, '')), '-', ''), ' ', '')) IN @isbnKeys
              ORDER BY CopyNumber, Id
              """;

        await using var connection = await _db.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<Book>(new CommandDefinition(
            sql,
            new { exact, isbnKeys },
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

    public async Task UpdateIsbnAsync(long id, string isbn, CancellationToken cancellationToken = default)
    {
        await using var connection = await _db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE Books SET Isbn = @isbn WHERE Id = @id",
            new { id, isbn = isbn.Trim() },
            cancellationToken: cancellationToken));
    }

    private static string? BlankToNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
