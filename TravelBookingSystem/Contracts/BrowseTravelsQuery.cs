using System.ComponentModel.DataAnnotations;

namespace TravelBookingSystem.Contracts;

/// <summary>Query-string filters for browsing the travel catalogue.</summary>
public sealed class BrowseTravelsQuery : IValidatableObject
{
    public const int MaxPageSize = 50;

    /// <summary>Matches against title or destination.</summary>
    [MaxLength(100)]
    public string? Search { get; set; }

    [MaxLength(300)]
    public string? Destination { get; set; }

    [MaxLength(200)]
    public string? TravelType { get; set; }

    /// <summary>Earliest start date (inclusive).</summary>
    public DateTime? StartFrom { get; set; }

    /// <summary>Latest start date (inclusive, whole day).</summary>
    public DateTime? StartTo { get; set; }

    [Range(typeof(decimal), "0", "99999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? MinPrice { get; set; }

    [Range(typeof(decimal), "0", "99999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? MaxPrice { get; set; }

    [Range(1, 10_000)]
    public int Page { get; set; } = 1;

    [Range(1, MaxPageSize)]
    public int PageSize { get; set; } = 20;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MinPrice is not null && MaxPrice is not null && MinPrice > MaxPrice)
            yield return new ValidationResult(
                "minPrice cannot be greater than maxPrice.", [nameof(MinPrice)]);

        if (StartFrom is not null && StartTo is not null && StartFrom.Value.Date > StartTo.Value.Date)
            yield return new ValidationResult(
                "startFrom cannot be later than startTo.", [nameof(StartFrom)]);
    }
}
