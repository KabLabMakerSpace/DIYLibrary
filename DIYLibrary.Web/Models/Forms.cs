using System.ComponentModel.DataAnnotations;

namespace DIYLibrary.Web.Models;

public sealed class LibrarianLoginForm
{
    [Required(ErrorMessage = "Scan your librarian membership badge.")]
    [StringLength(64)]
    [Display(Name = "Librarian badge")]
    public string BadgeBarcode { get; set; } = "";
}

public sealed class MemberForm
{
    [Required(ErrorMessage = "A name is required.")]
    [StringLength(120)]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "A badge barcode is required.")]
    [StringLength(64)]
    [Display(Name = "Badge barcode")]
    public string BadgeBarcode { get; set; } = "";

    [EmailAddress(ErrorMessage = "That email address does not look valid.")]
    [StringLength(200)]
    public string? Email { get; set; }

    [StringLength(40)]
    public string? Phone { get; set; }

    [Display(Name = "Librarian")]
    public bool IsLibrarian { get; set; }
}

public sealed class BookForm
{
    [Required(ErrorMessage = "A title is required.")]
    [StringLength(300)]
    public string Title { get; set; } = "";

    [StringLength(200)]
    public string? Author { get; set; }

    [StringLength(32)]
    public string? Isbn { get; set; }

    [StringLength(64)]
    [Display(Name = "RFID tag")]
    public string? RfidTagId { get; set; }

    [StringLength(500)]
    [Display(Name = "Cover URL")]
    public string? CoverUrl { get; set; }

    [Range(1, 99)]
    [Display(Name = "Copy number")]
    public int CopyNumber { get; set; } = 1;

    [Display(Name = "Librarian credential for")]
    public long? LibrarianMemberId { get; set; }
}

public sealed class IsbnImportForm
{
    [Required(ErrorMessage = "Enter an ISBN.")]
    [StringLength(32)]
    public string Isbn { get; set; } = "";
}
