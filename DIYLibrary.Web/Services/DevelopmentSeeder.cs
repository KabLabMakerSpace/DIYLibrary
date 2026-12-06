using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;

namespace DIYLibrary.Web.Services;

public static class SampleCatalog
{
    public const string AdaName = "Ada Lovelace";
    public const string AdaBarcode = "M-1001";
    public const string AdaEmail = "ada@kablab.example";

    public const string GraceName = "Grace Hopper";
    public const string GraceBarcode = "M-1002";
    public const string GraceEmail = "grace@kablab.example";

    /// <summary>Grace is the sample librarian. Scan M-1002 at the kiosk.</summary>
    public const string LibrarianBarcode = GraceBarcode;

    /// <summary>RFID on the sample book assigned to Grace. Scanning it signs her in. It has no ISBN.</summary>
    public const string StaffTitle = "Staff shelf token";
    public const string StaffRfid = "04C0FFEE000001";

    public const string NormanTitle = "The Design of Everyday Things";
    public const string NormanAuthor = "Don Norman";
    public const string NormanIsbn = "9780465050659";
    public const string NormanRfid = "04A1B2C3D4E5F6";

    public const string PragTitle = "The Pragmatic Programmer";
    public const string PragAuthor = "David Thomas and Andrew Hunt";
    public const string PragIsbn = "9780135957059";
    public const string PragRfid = "04B1C2D3E4F506";

    public const string MakeTitle = "Make: Electronics";
    public const string MakeAuthor = "Charles Platt";
    public const string MakeIsbn = "9781680450262";
    public const string MakeRfid = "04112233445566";
}

public sealed class DevelopmentSeeder
{
    private readonly IMemberRepository _members;
    private readonly IBookRepository _books;
    private readonly ILogger<DevelopmentSeeder> _logger;

    public DevelopmentSeeder(IMemberRepository members, IBookRepository books, ILogger<DevelopmentSeeder> logger)
    {
        _members = members;
        _books = books;
        _logger = logger;
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if (await _members.CountAsync(cancellationToken) > 0)
        {
            await EnsureSampleLibrarianAsync(cancellationToken);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        await _members.InsertAsync(new Member
        {
            Name = SampleCatalog.AdaName,
            CardBarcode = SampleCatalog.AdaBarcode,
            Email = SampleCatalog.AdaEmail,
            IsActive = true,
            CreatedAt = now
        }, cancellationToken);
        var grace = await _members.InsertAsync(new Member
        {
            Name = SampleCatalog.GraceName,
            CardBarcode = SampleCatalog.GraceBarcode,
            Email = SampleCatalog.GraceEmail,
            IsActive = true,
            IsLibrarian = true,
            CreatedAt = now
        }, cancellationToken);

        await _books.InsertAsync(Book(SampleCatalog.NormanTitle, SampleCatalog.NormanAuthor, SampleCatalog.NormanIsbn, SampleCatalog.NormanRfid, now), cancellationToken);
        await _books.InsertAsync(Book(SampleCatalog.PragTitle, SampleCatalog.PragAuthor, SampleCatalog.PragIsbn, SampleCatalog.PragRfid, now), cancellationToken);
        await _books.InsertAsync(Book(SampleCatalog.MakeTitle, SampleCatalog.MakeAuthor, SampleCatalog.MakeIsbn, SampleCatalog.MakeRfid, now), cancellationToken);
        await _books.InsertAsync(new Book
        {
            Title = SampleCatalog.StaffTitle,
            RfidTagId = SampleCatalog.StaffRfid,
            CopyNumber = 1,
            Status = BookStatus.Available,
            AddedAt = now,
            LibrarianMemberId = grace.Id
        }, cancellationToken);

        _logger.LogInformation("Seeded sample members and books for Development.");
    }

    // A development database seeded before librarians existed has no one who can open the admin area.
    private async Task EnsureSampleLibrarianAsync(CancellationToken cancellationToken)
    {
        if (await _members.CountActiveLibrariansAsync(cancellationToken) > 0)
        {
            return;
        }

        var grace = await _members.GetByBarcodeAsync(SampleCatalog.GraceBarcode, cancellationToken);
        if (grace is not null)
        {
            await _members.SetLibrarianAsync(grace.Id, true, cancellationToken);
            await _members.SetActiveAsync(grace.Id, true, cancellationToken);
            _logger.LogInformation("Made the sample member {Barcode} a librarian for Development.", SampleCatalog.GraceBarcode);
        }
    }

    private static Book Book(string title, string author, string isbn, string rfid, DateTimeOffset addedAt) =>
        new()
        {
            Title = title,
            Author = author,
            Isbn = isbn,
            RfidTagId = rfid,
            CopyNumber = 1,
            CoverUrl = $"https://covers.openlibrary.org/b/isbn/{isbn}-L.jpg",
            Status = BookStatus.Available,
            AddedAt = addedAt
        };
}
