using System.ComponentModel.DataAnnotations;
using System.Globalization;
using TravelBookingSystem.Contracts;
using Xunit;

namespace TravelBookingSystem.Tests;

public sealed class TravelPriceValidationTests
{
    [Theory]
    [InlineData("lv-LV")]
    [InlineData("en-US")]
    public void Price_validation_preserves_boundaries_and_precision_in_each_culture(string culture)
    {
        using var cultureScope = new TestCultureScope(culture);
        (decimal? Price, bool Valid)[] cases =
        [
            (null, false), (-5m, false), (0m, false), (0.001m, false),
            (0.01m, true), (349.99m, true), (10.555m, false),
            (SaveTravelRequest.MaxPrice, true), (100_000_000m, false)
        ];

        foreach (var (price, expected) in cases)
        {
            var request = new SaveTravelRequest
            {
                Title = "Riga Weekend", Destination = "Riga", TravelType = "City",
                StartDate = DateTime.UtcNow.Date.AddDays(10),
                EndDate = DateTime.UtcNow.Date.AddDays(12), Capacity = 10,
                PricePerPerson = price
            };
            var errors = new List<ValidationResult>();
            var valid = Validator.TryValidateObject(request, new ValidationContext(request), errors, true);
            Assert.Equal(expected, valid);
            if (!expected)
                Assert.Contains(errors, error => error.MemberNames.Contains(nameof(SaveTravelRequest.PricePerPerson)));
        }
    }
}

// Current cultures flow through async test requests without changing process defaults.
internal sealed class TestCultureScope : IDisposable
{
    private readonly CultureInfo previousCulture = CultureInfo.CurrentCulture;
    private readonly CultureInfo previousUiCulture = CultureInfo.CurrentUICulture;

    public TestCultureScope(string name)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = previousCulture;
        CultureInfo.CurrentUICulture = previousUiCulture;
    }
}
