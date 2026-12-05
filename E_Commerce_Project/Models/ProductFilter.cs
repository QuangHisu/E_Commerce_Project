using System.ComponentModel.DataAnnotations;

namespace E_Commerce_Project.Models;

public sealed class ProductFilter : IValidatableObject
{
    [StringLength(200)]
    public string? Search { get; set; }

    [StringLength(100)]
    public string? Category { get; set; }

    [Range(typeof(decimal), "0", "79228162514264337593543950335", ErrorMessage = "Minimum price must be zero or greater.")]
    public decimal? MinPrice { get; set; }

    [Range(typeof(decimal), "0", "79228162514264337593543950335", ErrorMessage = "Maximum price must be zero or greater.")]
    public decimal? MaxPrice { get; set; }

    [RegularExpression("^(in-stock|out-of-stock)$", ErrorMessage = "Choose a valid availability option.")]
    public string? Availability { get; set; }

    [RegularExpression("^(price|price-desc|name-desc)$", ErrorMessage = "Choose a valid sort option.")]
    public string? Sort { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MinPrice.HasValue && MaxPrice.HasValue && MinPrice > MaxPrice)
            yield return new ValidationResult("Maximum price must be greater than or equal to minimum price.",
                new[] { nameof(MaxPrice) });
    }
}
