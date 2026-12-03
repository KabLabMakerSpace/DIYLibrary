using System.ComponentModel.DataAnnotations;
using DIYLibrary.Web.Services;
using Microsoft.Extensions.Hosting;

namespace DIYLibrary.Web.Models;

public sealed class PinForm
{
    [Required(ErrorMessage = "Enter the staff PIN.")]
    [DataType(DataType.Password)]
    [StaffPin]
    public string Pin { get; set; } = "";
}

public sealed class StaffPinAttribute : ValidationAttribute
{
    public StaffPinAttribute() => ErrorMessage = "Enter a staff PIN of at least 6 digits.";

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        var pin = value as string ?? "";
        if (pin.Length == 0)
        {
            return ValidationResult.Success;
        }

        var environment = validationContext.GetService(typeof(IHostEnvironment)) as IHostEnvironment;
        var allowDevelopmentPin = environment is not null && !environment.IsProduction();
        return PinRules.IsAcceptable(pin, allowDevelopmentPin)
            ? ValidationResult.Success
            : new ValidationResult(ErrorMessage);
    }
}

public sealed class MemberForm
{
    [Required(ErrorMessage = "A name is required.")]
    [StringLength(120)]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "A card barcode is required.")]
    [StringLength(64)]
    [Display(Name = "Card barcode")]
    public string CardBarcode { get; set; } = "";

    [EmailAddress(ErrorMessage = "That email address does not look valid.")]
    [StringLength(200)]
    public string? Email { get; set; }

    [StringLength(40)]
    public string? Phone { get; set; }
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
}

public sealed class IsbnImportForm
{
    [Required(ErrorMessage = "Enter an ISBN.")]
    [StringLength(32)]
    public string Isbn { get; set; } = "";
}
