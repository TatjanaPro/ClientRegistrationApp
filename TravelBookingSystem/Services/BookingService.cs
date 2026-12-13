
using System.Data;
using System.ComponentModel.DataAnnotations;
using TravelBookingSystem.Contracts;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;

namespace TravelBookingSystem.Services;

public class BookingService
{
    private readonly ApplicationDbContext _context;

    public BookingService(ApplicationDbContext context)
    {
        _context = context;
    }

    // Calculate booking price
    public decimal CalculateTotalPrice(
        decimal pricePerPerson,
        int personCount)
    {
        if (pricePerPerson < 0)
            throw new ArgumentOutOfRangeException(
                nameof(pricePerPerson));

        if (personCount < 1 || personCount > 100)
            throw new ArgumentOutOfRangeException(
                nameof(personCount));

        return pricePerPerson * personCount;
    }

    // Check travel availability
    public async Task<object> CheckAvailabilityAsync(
        int travelId,
        int personCount,
        CancellationToken cancellationToken = default)
    {
        if (personCount < 1 || personCount > 100)
            throw new ArgumentOutOfRangeException(
                nameof(personCount));

        var travel = await _context.Travels
            .FirstOrDefaultAsync(
                t => t.Id == travelId,
                cancellationToken);

        if (travel == null)
            throw new KeyNotFoundException("Travel not found.");

        int bookedSeats = await _context.Bookings
            .Where(b =>
                b.TravelId == travelId &&
                (b.Status == BookingStatus.Pending ||
                 b.Status == BookingStatus.Confirmed))
            .SumAsync(
                b => (int?)b.PersonCount,
                cancellationToken) ?? 0;

        int availableSeats = travel.Capacity - bookedSeats;

        return new
        {
            TravelId = travel.Id,
            TravelTitle = travel.Title,
            Capacity = travel.Capacity,
            BookedSeats = bookedSeats,
            AvailableSeats = Math.Max(0, availableSeats),
            RequestedSeats = personCount,
            IsAvailable = travel.IsActive &&
                          availableSeats >= personCount
        };
    }

    // Create booking
    public async Task<Booking> CreateBookingAsync(
        string userId,
        int travelId,
        int personCount,
        CancellationToken cancellationToken = default)
    {
        return await CreateBookingCoreAsync(userId, travelId, personCount, null, cancellationToken);
    }

    public Task<Booking> CreateBookingWithTravellersAsync(string userId, int travelId,
        int personCount, IReadOnlyList<BookingTravellerInput> travellers,
        CancellationToken cancellationToken = default)
    {
        if (personCount < 1 || personCount > 100 || travellers.Count != personCount)
            throw new ArgumentException("Provide traveller information for every passenger.");
        foreach (var traveller in travellers)
            Validator.ValidateObject(traveller, new ValidationContext(traveller), true);
        return CreateBookingCoreAsync(userId, travelId, personCount, travellers, cancellationToken);
    }

    private async Task<Booking> CreateBookingCoreAsync(string userId, int travelId, int personCount,
        IReadOnlyList<BookingTravellerInput>? travellers, CancellationToken cancellationToken)
    {
        if (personCount < 1 || personCount > 100)
            throw new ArgumentOutOfRangeException(nameof(personCount));

        // Serializable transaction protects capacity check
        using var transaction =
            await _context.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken);

        var travel = await _context.Travels
            .FirstOrDefaultAsync(
                t => t.Id == travelId,
                cancellationToken);

        if (travel == null)
            throw new KeyNotFoundException("Travel not found.");

        if (!travel.IsActive)
            throw new InvalidOperationException(
                "This travel is not active.");

        int bookedSeats = await _context.Bookings
            .Where(b =>
                b.TravelId == travelId &&
                (b.Status == BookingStatus.Pending ||
                 b.Status == BookingStatus.Confirmed))
            .SumAsync(
                b => (int?)b.PersonCount,
                cancellationToken) ?? 0;

        if (bookedSeats + personCount > travel.Capacity)
            throw new InvalidOperationException(
                "Not enough available seats.");

        decimal totalPrice = CalculateTotalPrice(
            travel.PricePerPerson,
            personCount);

        var booking = new Booking
        {
            BookingNumber = "BK-" +
                Guid.NewGuid().ToString("N")[..12].ToUpperInvariant(),

            UserId = userId,
            TravelId = travelId,
            PersonCount = personCount,
            TotalPrice = totalPrice,
            Status = BookingStatus.Pending,
            CreatedAt = DateTime.UtcNow
        };

        if (travellers is not null)
        {
            if (travel.StartDate.Date < DateTime.UtcNow.Date)
                throw new InvalidOperationException("This travel has already started.");
            foreach (var traveller in travellers)
                booking.Travellers.Add(new Traveller
                {
                    FirstName = traveller.FirstName.Trim(), LastName = traveller.LastName.Trim(),
                    DateOfBirth = traveller.DateOfBirth!.Value.Date
                });
        }

        _context.Bookings.Add(booking);

        await _context.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return booking;
    }

    // Update the number of people on an existing pending booking.
    // A client can update only their own booking; the controller supplies the authenticated user ID.
    public async Task<Booking?> UpdateBookingAsync(
        string userId,
        int bookingId,
        int personCount,
        CancellationToken cancellationToken = default)
    {
        if (personCount < 1 || personCount > 100)
            throw new ArgumentOutOfRangeException(nameof(personCount),
                "Person count must be between 1 and 100.");

        await using var transaction =
            await _context.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken);

        var booking = await _context.Bookings
            .Include(b => b.Travel)
            .FirstOrDefaultAsync(
                b => b.Id == bookingId && b.UserId == userId,
                cancellationToken);

        if (booking == null)
            return null;

        if (booking.Status != BookingStatus.Pending)
            throw new InvalidOperationException(
                "Only pending bookings can be edited.");

        if (!booking.Travel.IsActive)
            throw new InvalidOperationException(
                "This travel is not active and the booking cannot be edited.");

        // Exclude the current booking when calculating occupied seats.
        int bookedSeats = await _context.Bookings
            .Where(b =>
                b.TravelId == booking.TravelId &&
                b.Id != booking.Id &&
                (b.Status == BookingStatus.Pending ||
                 b.Status == BookingStatus.Confirmed))
            .SumAsync(b => (int?)b.PersonCount, cancellationToken) ?? 0;

        if (bookedSeats + personCount > booking.Travel.Capacity)
            throw new InvalidOperationException(
                "Not enough available seats for the requested person count.");

        booking.PersonCount = personCount;
        booking.TotalPrice = CalculateTotalPrice(
            booking.Travel.PricePerPerson,
            personCount);

        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return booking;
    }

    // Confirm a pending booking. The controller restricts this operation to Admin users.
    public async Task<Booking?> ConfirmBookingAsync(
        int bookingId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction =
            await _context.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken);

        var booking = await _context.Bookings
            .Include(b => b.Travel)
            .FirstOrDefaultAsync(b => b.Id == bookingId, cancellationToken);

        if (booking == null)
            return null;

        if (booking.Status != BookingStatus.Pending)
            throw new InvalidOperationException(
                "Only pending bookings can be confirmed.");

        if (!booking.Travel.IsActive)
            throw new InvalidOperationException(
                "Bookings for inactive travel cannot be confirmed.");

        booking.Status = BookingStatus.Confirmed;

        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return booking;
    }

    public static bool CanCancel(BookingStatus status) =>
        status is BookingStatus.Pending or BookingStatus.Confirmed;

    public async Task<Booking?> CancelBookingAsync(string userId, int bookingId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var booking = await _context.Bookings.FirstOrDefaultAsync(
            b => b.Id == bookingId && b.UserId == userId, cancellationToken);
        if (booking is null) return null;
        if (booking.Status == BookingStatus.Cancelled)
            throw new InvalidOperationException("Booking is already cancelled.");
        if (!CanCancel(booking.Status))
            throw new InvalidOperationException("Completed bookings cannot be cancelled.");
        booking.Status = BookingStatus.Cancelled;
        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        // Availability already excludes cancelled bookings; no capacity counter is changed.
        return booking;
    }

}
