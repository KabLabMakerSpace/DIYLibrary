using DIYLibrary.Web.Data;
using DIYLibrary.Web.Models;

namespace DIYLibrary.Web.Services;

public readonly record struct SampleBook(string Title, string Author, string Isbn);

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

    public const string NormanTitle = "The Design of Everyday Things";
    public const string NormanAuthor = "Don Norman";
    public const string NormanIsbn = "9780465050659";

    public const string PragTitle = "The Pragmatic Programmer";
    public const string PragAuthor = "David Thomas and Andrew Hunt";
    public const string PragIsbn = "9780135957059";

    public const string MakeTitle = "Make: Electronics";
    public const string MakeAuthor = "Charles Platt";
    public const string MakeIsbn = "9781680450262";

    public static IReadOnlyList<SampleBook> Books { get; } =
    [
        new(NormanTitle, NormanAuthor, NormanIsbn),
        new(PragTitle, PragAuthor, PragIsbn),
        new(MakeTitle, MakeAuthor, MakeIsbn),
        new("Practical Electronics for Inventors", "Paul Scherz and Simon Monk", "9781259587542"),
        new("The Art of Electronics", "Paul Horowitz and Winfield Hill", "9780521809269"),
        new("Getting Started with Arduino", "Massimo Banzi and Michael Shiloh", "9781449363338"),
        new("Arduino Cookbook", "Michael Margolis and Brian Jepson", "9781491903520"),
        new("Raspberry Pi User Guide", "Eben Upton and Gareth Halfacree", "9781119264361"),
        new("Learn Robotics with Raspberry Pi", "Matt Timmons-Brown", "9781593279202"),
        new("Getting Started with Raspberry Pi", "Matt Richardson and Shawn Wallace", "9781680452464"),
        new("Getting Started with 3D Printing", "Liza Wallach Kloski and Nick Kloski", "9781680450200"),
        new("Mastering 3D Printing", "Joan Horvath", "9781484200261"),
        new("Understanding Wood", "R. Bruce Hoadley", "9781561583584"),
        new("Tage Frid Teaches Woodworking", "Tage Frid", "9781561588268"),
        new("The Why and How of Woodworking", "Michael Pekovich", "9781631869273"),
        new("Rosie Revere, Engineer", "Andrea Beaty", "9781419708459"),
        new("Ada Twist, Scientist", "Andrea Beaty", "9781419721373"),
        new("Iggy Peck, Architect", "Andrea Beaty", "9780810911062"),
        new("The Most Magnificent Thing", "Ashley Spires", "9781554537044"),
        new("What Do You Do with an Idea?", "Kobi Yamada", "9781938298073"),
        new("The Way Things Work Now", "David Macaulay", "9780544824386"),
        new("The Boy Who Harnessed the Wind", "William Kamkwamba and Bryan Mealer", "9780803735118"),
        new("The Wild Robot", "Peter Brown", "9780316381994"),
        new("Wonder", "R. J. Palacio", "9780375869020"),
        new("Charlotte's Web", "E. B. White", "9780064400558"),
        new("The Hobbit", "J. R. R. Tolkien", "9780547928227"),
        new("Code", "Charles Petzold", "9780735611313"),
        new("The Mythical Man-Month", "Frederick P. Brooks Jr.", "9780201835953"),
        new("Clean Code", "Robert C. Martin", "9780132350884"),
        new("Shop Class as Soulcraft", "Matthew B. Crawford", "9780143117469"),
        new("Zen and the Art of Motorcycle Maintenance", "Robert M. Pirsig", "9780060839871"),
        new("The Soul of a New Machine", "Tracy Kidder", "9780316491976"),
        new("The Martian", "Andy Weir", "9780553418026")
    ];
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
        if (await _members.CountAsync(cancellationToken) == 0)
        {
            var now = DateTimeOffset.UtcNow;
            await _members.InsertAsync(new Member
            {
                Name = SampleCatalog.AdaName,
                BadgeBarcode = SampleCatalog.AdaBarcode,
                Email = SampleCatalog.AdaEmail,
                IsActive = true,
                CreatedAt = now
            }, cancellationToken);
            await _members.InsertAsync(new Member
            {
                Name = SampleCatalog.GraceName,
                BadgeBarcode = SampleCatalog.GraceBarcode,
                Email = SampleCatalog.GraceEmail,
                IsActive = true,
                IsLibrarian = true,
                CreatedAt = now
            }, cancellationToken);
            _logger.LogInformation("Seeded sample members for Development.");
        }
        else
        {
            await EnsureSampleLibrarianAsync(cancellationToken);
        }

        var added = await EnsureSampleBooksAsync(cancellationToken);
        if (added > 0)
        {
            _logger.LogInformation("Seeded {Count} sample books for Development.", added);
        }
    }

    // A development database seeded before librarians existed has no one who can open the admin area.
    private async Task EnsureSampleLibrarianAsync(CancellationToken cancellationToken)
    {
        if (await _members.CountActiveLibrariansAsync(cancellationToken) > 0)
        {
            return;
        }

        var grace = await _members.GetByBadgeAsync(SampleCatalog.GraceBarcode, cancellationToken);
        if (grace is not null)
        {
            await _members.SetLibrarianAsync(grace.Id, true, cancellationToken);
            await _members.SetActiveAsync(grace.Id, true, cancellationToken);
            _logger.LogInformation("Made the sample member {Barcode} a librarian for Development.", SampleCatalog.GraceBarcode);
        }
    }

    // Existing rows are matched on ISBN digits, so a database that already has the
    // original three books only gains the ones that are missing.
    private async Task<int> EnsureSampleBooksAsync(CancellationToken cancellationToken)
    {
        var have = new HashSet<string>(StringComparer.Ordinal);
        foreach (var book in await _books.ListAsync(cancellationToken))
        {
            var digits = IsbnDigits(book.Isbn);
            if (digits.Length > 0)
            {
                have.Add(digits);
            }
        }

        var now = DateTimeOffset.UtcNow;
        var added = 0;
        foreach (var sample in SampleCatalog.Books)
        {
            if (!have.Add(IsbnDigits(sample.Isbn)))
            {
                continue;
            }

            await _books.InsertAsync(Book(sample.Title, sample.Author, sample.Isbn, now), cancellationToken);
            added++;
        }

        return added;
    }

    private static string IsbnDigits(string? isbn)
    {
        if (string.IsNullOrWhiteSpace(isbn))
        {
            return "";
        }

        return new string(isbn.Where(char.IsAsciiDigit).ToArray());
    }

    private static Book Book(string title, string author, string isbn, DateTimeOffset addedAt) =>
        new()
        {
            Title = title,
            Author = author,
            Isbn = isbn,
            CopyNumber = 1,
            CoverUrl = $"https://covers.openlibrary.org/b/isbn/{isbn}-L.jpg",
            Status = BookStatus.Available,
            AddedAt = addedAt
        };
}
