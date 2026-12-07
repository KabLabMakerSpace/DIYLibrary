using DIYLibrary.Tests.Support;
using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Dapper;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Tests;

public sealed class MigrationTests
{
    [Fact]
    public async Task Dropping_rfid_keeps_existing_books_and_loans()
    {
        var root = Directory.CreateTempSubdirectory("diylibrary-migrate-").FullName;
        try
        {
            var options = Options.Create(new LibraryOptions
            {
                DatabasePath = Path.Combine(root, "library.db")
            });
            var db = new DbConnectionFactory(options, new TestHostEnvironment(root));
            await ApplyScriptsBeforeRfidDropAsync(db);

            await using (var connection = await db.OpenAsync())
            {
                await connection.ExecuteAsync(
                    """
                    INSERT INTO Members (Name, BadgeBarcode, IsActive, IsLibrarian, CreatedAt)
                    VALUES ('Grace Hopper', 'M-1002', 1, 1, '2026-01-01T00:00:00+00:00');
                    INSERT INTO Books (Isbn, Title, Author, CopyNumber, RfidTagId, Status, AddedAt, LibrarianMemberId)
                    VALUES ('9780465050659', 'The Design of Everyday Things', 'Don Norman', 1, '04A1B2C3D4E5F6', 'OnLoan', '2026-01-01T00:00:00+00:00', 1);
                    INSERT INTO Loans (BookId, MemberId, CheckedOutAt, DueAt)
                    VALUES (1, 1, '2026-01-01T00:00:00+00:00', '2026-01-15T00:00:00+00:00');
                    """);
            }

            await new MigrationRunner(db, NullLogger<MigrationRunner>.Instance).ApplyAsync();

            await using var check = await db.OpenAsync();
            var columns = (await check.QueryAsync<string>("SELECT name FROM pragma_table_info('Books')")).ToList();
            Assert.DoesNotContain("RfidTagId", columns);
            Assert.DoesNotContain("LibrarianMemberId", columns);
            Assert.Contains("Isbn", columns);

            var title = await check.ExecuteScalarAsync<string>("SELECT Title FROM Books WHERE Id = 1");
            Assert.Equal("The Design of Everyday Things", title);
            var openLoans = await check.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM Loans WHERE BookId = 1 AND ReturnedAt IS NULL");
            Assert.Equal(1, openLoans);

            var nextId = await check.ExecuteScalarAsync<long>(
                """
                INSERT INTO Books (Isbn, Title, CopyNumber, Status, AddedAt)
                VALUES ('9780135957059', 'The Pragmatic Programmer', 1, 'Available', '2026-01-02T00:00:00+00:00');
                SELECT last_insert_rowid();
                """);
            Assert.Equal(2, nextId);

            var rejected = await Record.ExceptionAsync(() => check.ExecuteAsync(
                """
                INSERT INTO Loans (BookId, MemberId, CheckedOutAt, DueAt)
                VALUES (99, 1, '2026-01-01T00:00:00+00:00', '2026-01-15T00:00:00+00:00')
                """));
            Assert.NotNull(rejected);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task Rfid_only_copy_gets_a_barcode_and_its_open_loan_can_be_returned()
    {
        var root = Directory.CreateTempSubdirectory("diylibrary-backfill-").FullName;
        try
        {
            var options = Options.Create(new LibraryOptions
            {
                DatabasePath = Path.Combine(root, "library.db"),
                LoanDays = 14
            });
            var db = new DbConnectionFactory(options, new TestHostEnvironment(root));
            await ApplyScriptsBeforeRfidDropAsync(db);

            await using (var connection = await db.OpenAsync())
            {
                await connection.ExecuteAsync(
                    """
                    INSERT INTO Members (Name, BadgeBarcode, IsActive, IsLibrarian, CreatedAt)
                    VALUES ('Ada Lovelace', 'M-1001', 1, 0, '2026-01-01T00:00:00+00:00');
                    INSERT INTO Books (Isbn, Title, CopyNumber, RfidTagId, Status, AddedAt)
                    VALUES ('9780465050659', 'Kept', 1, '04KEEP00000001', 'Available', '2026-01-01T00:00:00+00:00');
                    INSERT INTO Books (Isbn, Title, CopyNumber, RfidTagId, Status, AddedAt)
                    VALUES (NULL, 'Tag only', 1, '04TAGONLY000001', 'OnLoan', '2026-01-01T00:00:00+00:00');
                    INSERT INTO Loans (BookId, MemberId, CheckedOutAt, DueAt)
                    VALUES (2, 1, '2026-01-01T00:00:00+00:00', '2026-01-15T00:00:00+00:00');
                    """);
            }

            await new MigrationRunner(db, NullLogger<MigrationRunner>.Instance).ApplyAsync();

            var books = new BookRepository(db);
            var kept = await books.GetByIdAsync(1);
            var tagOnly = await books.GetByIdAsync(2);
            Assert.Equal("9780465050659", kept!.Isbn);
            Assert.Equal("B-2", tagOnly!.Isbn);
            Assert.Equal("Tag only", tagOnly.Title);

            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero));
            var loans = new LoanService(
                options,
                clock,
                new MemberRepository(db),
                books,
                new LoanRepository(db),
                new EventRepository(db),
                NullLogger<LoanService>.Instance);
            var returned = await loans.ToggleAsync(1, "b-2");

            Assert.Equal(LoanAction.Returned, returned.Action);
            Assert.Equal(tagOnly.Id, returned.Book!.Id);
            Assert.Null(await new LoanRepository(db).GetOpenByBookIdAsync(tagOnly.Id));
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task Backfill_does_not_reuse_a_barcode_another_copy_already_has()
    {
        var root = Directory.CreateTempSubdirectory("diylibrary-backfill-clash-").FullName;
        try
        {
            var options = Options.Create(new LibraryOptions
            {
                DatabasePath = Path.Combine(root, "library.db")
            });
            var db = new DbConnectionFactory(options, new TestHostEnvironment(root));
            await ApplyScriptsBeforeRfidDropAsync(db);

            await using (var connection = await db.OpenAsync())
            {
                await connection.ExecuteAsync(
                    """
                    INSERT INTO Books (Isbn, Title, CopyNumber, RfidTagId, Status, AddedAt)
                    VALUES ('b-2', 'Already labeled', 1, '04AAA', 'Available', '2026-01-01T00:00:00+00:00');
                    INSERT INTO Books (Isbn, Title, CopyNumber, RfidTagId, Status, AddedAt)
                    VALUES (NULL, 'Needs a code', 1, '04BBB', 'Available', '2026-01-01T00:00:00+00:00');
                    """);
            }

            await new MigrationRunner(db, NullLogger<MigrationRunner>.Instance).ApplyAsync();

            var books = new BookRepository(db);
            Assert.Equal("b-2", (await books.GetByIdAsync(1))!.Isbn);
            Assert.Equal("B-2-1", (await books.GetByIdAsync(2))!.Isbn);

            var matches = await books.FindAllByScanCodeAsync("B-2-1");
            Assert.Equal(2, Assert.Single(matches).Id);
            Assert.Equal(1, Assert.Single(await books.FindAllByScanCodeAsync("B-2")).Id);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static async Task ApplyScriptsBeforeRfidDropAsync(IDbConnectionFactory db)
    {
        var assembly = typeof(MigrationRunner).Assembly;
        const string marker = ".Migrations.";
        var scripts = assembly.GetManifestResourceNames()
            .Where(name => name.Contains(marker, StringComparison.Ordinal) && name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .Select(name => (Resource: name, Script: name[(name.LastIndexOf(marker, StringComparison.Ordinal) + marker.Length)..]))
            .Where(pair => string.Compare(pair.Script, "005_DropRfid.sql", StringComparison.Ordinal) < 0)
            .OrderBy(pair => pair.Script, StringComparer.Ordinal)
            .ToList();

        await using var connection = await db.OpenAsync();
        await connection.ExecuteAsync(
            """
            CREATE TABLE IF NOT EXISTS SchemaVersions (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ScriptName TEXT NOT NULL UNIQUE,
                AppliedAt TEXT NOT NULL
            );
            """);

        foreach (var (resource, script) in scripts)
        {
            await using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"Missing migration resource {resource}.");
            using var reader = new StreamReader(stream);
            var sql = await reader.ReadToEndAsync();
            await connection.ExecuteAsync(sql);
            await connection.ExecuteAsync(
                """
                INSERT INTO SchemaVersions (ScriptName, AppliedAt)
                VALUES (@script, @appliedAt)
                """,
                new { script, appliedAt = "2026-01-01T00:00:00+00:00" });
        }
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public TestHostEnvironment(string contentRoot) => ContentRootPath = contentRoot;

        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "DIYLibrary.Tests";
        public string ContentRootPath { get; set; }
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
