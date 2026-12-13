using System.ComponentModel.DataAnnotations;

namespace TravelBookingSystem.Contracts;

public sealed class BookingTravellerInput : IValidatableObject
{
    [Required, StringLength(100)]
    public string FirstName { get; set; } = string.Empty;

    [Required, StringLength(100)]
    public string LastName { get; set; } = string.Empty;

    [Required, DataType(DataType.Date)]
    public DateTime? DateOfBirth { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (DateOfBirth is { } date && (date.Date > DateTime.UtcNow.Date || date.Year < 1900))
            yield return new ValidationResult("Enter a date of birth between 1900 and today.", [nameof(DateOfBirth)]);
    }
}
