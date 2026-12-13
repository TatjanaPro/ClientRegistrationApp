using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Contracts;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;

namespace TravelBookingSystem.Services;

public sealed record CatalogOffer(Travel Travel, int AvailablePlaces);

public static class TravelCatalogQueries
{
    public static IQueryable<Travel> Upcoming(ApplicationDbContext db)
    {
        var today = DateTime.UtcNow.Date;
        return db.Travels.AsNoTracking().Where(t => t.IsActive && t.StartDate >= today);
    }

    public static IQueryable<Travel> Filter(IQueryable<Travel> travels, BrowseTravelsQuery query,
        bool partialDestination = false)
    {
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            travels = travels.Where(t => t.Title.Contains(search) || t.Destination.Contains(search));
        }
        if (!string.IsNullOrWhiteSpace(query.Destination))
        {
            var destination = query.Destination.Trim();
            if (partialDestination)
            {
                var match = destination.ToLowerInvariant();
                travels = travels.Where(t => t.Destination.ToLower().Contains(match));
            }
            else travels = travels.Where(t => t.Destination == destination);
        }
        if (!string.IsNullOrWhiteSpace(query.TravelType))
        {
            var type = query.TravelType.Trim();
            travels = travels.Where(t => t.TravelType == type);
        }
        if (query.MinPrice is { } min) travels = travels.Where(t => t.PricePerPerson >= min);
        if (query.MaxPrice is { } max) travels = travels.Where(t => t.PricePerPerson <= max);
        if (query.StartFrom is { } from) travels = travels.Where(t => t.StartDate >= from.Date);
        if (query.StartTo is { } to) travels = travels.Where(t => t.StartDate.Date <= to.Date);
        return travels;
    }

    public static IQueryable<CatalogOffer> WithAvailability(IQueryable<Travel> travels) => travels.Select(t =>
        new CatalogOffer(t, Math.Max(0, t.Capacity - (t.Bookings
            .Where(b => b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed)
            .Sum(b => (int?)b.PersonCount) ?? 0))));
}
