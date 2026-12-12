namespace TravelBookingSystem.Contracts;

public sealed record TravelResponse(
    int Id,
    string Title,
    string Destination,
    string Description,
    string TravelType,
    DateTime StartDate,
    DateTime EndDate,
    decimal PricePerPerson,
    int Capacity,
    string ImageUrl);
