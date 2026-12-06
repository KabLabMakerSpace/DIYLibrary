using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;
using DIYLibrary.Web.Services;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DIYLibrary.Tests.Support;

public sealed class FixedTimeProvider : TimeProvider
{
    public FixedTimeProvider(DateTimeOffset utcNow) => UtcNow = utcNow;

    public DateTimeOffset UtcNow { get; }

    public override DateTimeOffset GetUtcNow() => UtcNow;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

public sealed class TestLibrary : IDisposable
{
    public string Root { get; }
    public FixedTimeProvider Clock { get; }
    public IDbConnectionFactory Db { get; }
    public MemberRepository Members { get; }
    public BookRepository Books { get; }
    public LoanRepository LoanRepository { get; }
    public LoanService Loans { get; }

    public TestLibrary(int loanDays = 14, DateTimeOffset? now = null)
    {
        Root = Directory.CreateTempSubdirectory("diylibrary-tests-").FullName;
        Clock = new FixedTimeProvider(now ?? new DateTimeOffset(2026, 12, 2, 15, 0, 0, TimeSpan.Zero));
        var options = Options.Create(new LibraryOptions
        {
            DatabasePath = Path.Combine(Root, "library.db"),
            LoanDays = loanDays,
            KioskTimeoutSeconds = 30,
            RfidMode = nameof(RfidMode.Keyboard)
        });
        Db = new DbConnectionFactory(options, new TestHostEnvironment(Root));
        var migrator = new MigrationRunner(Db, NullLogger<MigrationRunner>.Instance);
        migrator.ApplyAsync().GetAwaiter().GetResult();
        migrator.ApplyAsync().GetAwaiter().GetResult();
        Members = new MemberRepository(Db);
        Books = new BookRepository(Db);
        LoanRepository = new LoanRepository(Db);
        Loans = new LoanService(
            options,
            Clock,
            Members,
            Books,
            LoanRepository,
            new EventRepository(Db),
            NullLogger<LoanService>.Instance);
    }

    public Task<Member> AddMemberAsync(string name, string barcode, bool active = true, bool librarian = false) =>
        Members.InsertAsync(new Member
        {
            Name = name,
            BadgeBarcode = barcode,
            IsActive = active,
            IsLibrarian = librarian,
            CreatedAt = Clock.GetUtcNow()
        });

    public Task<Book> AddBookAsync(string title, string? isbn, string? rfid, int copy = 1) =>
        Books.InsertAsync(new Book
        {
            Title = title,
            Isbn = isbn,
            RfidTagId = rfid,
            CopyNumber = copy,
            Status = BookStatus.Available,
            AddedAt = Clock.GetUtcNow()
        });

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // The test still proved the behavior if a handle lingers for a moment.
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
