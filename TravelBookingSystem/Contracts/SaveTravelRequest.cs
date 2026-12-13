using System.ComponentModel.DataAnnotations;

namespace TravelBookingSystem.Contracts;

/// <summary>Body for creating or replacing a travel (admin only).</summary>
public sealed class SaveTravelRequest : IValidatableObject
{
    // Matches the decimal(10,2) column for PricePerPerson.
    public const decimal MaxPrice = 99_999_999.99m;
    public const int MaxCapacity = 10_000;

    [Required, StringLength(300)]
    public string Title { get; init; } = string.Empty;

    [Required, StringLength(300)]
    public string Destination { get; init; } = string.Empty;

    [StringLength(1500)]
    public string? Description { get; init; }

    [Required, StringLength(200)]
    public string TravelType { get; init; } = string.Empty;

    [Required]
    public DateTime? StartDate { get; init; }

    [Required]
    public DateTime? EndDate { get; init; }

    [Required, Range(typeof(decimal), "0.01", "99999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? PricePerPerson { get; init; }

    [Required, Range(1, MaxCapacity)]
    public int? Capacity { get; init; }

    [StringLength(400)]
    public string? ImageUrl { get; init; }

    public bool IsActive { get; init; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartDate is not null && EndDate is not null && EndDate.Value < StartDate.Value)
            yield return new ValidationResult("endDate cannot be earlier than startDate.", [nameof(EndDate)]);

        if (PricePerPerson is not null && decimal.Round(PricePerPerson.Value, 2) != PricePerPerson.Value)
            yield return new ValidationResult("pricePerPerson can have at most 2 decimal places.", [nameof(PricePerPerson)]);

        if (!string.IsNullOrWhiteSpace(ImageUrl) &&
            (!Uri.TryCreate(ImageUrl.Trim(), UriKind.Absolute, out var uri) ||
             (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)))
            yield return new ValidationResult("imageUrl must be an absolute http or https URL.", [nameof(ImageUrl)]);
    }
}
