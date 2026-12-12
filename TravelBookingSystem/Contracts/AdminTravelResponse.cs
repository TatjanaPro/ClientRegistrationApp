namespace TravelBookingSystem.Contracts;

public sealed record AdminTravelResponse(
    int Id,
    string Title,
    string Destination,
    string Description,
    string TravelType,
    DateTime StartDate,
    DateTime EndDate,
    decimal PricePerPerson,
    int Capacity,
    string ImageUrl,
    bool IsActive,
    int BookingCount);
