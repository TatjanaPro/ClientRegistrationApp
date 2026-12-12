using System.ComponentModel.DataAnnotations;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using TravelBookingSystem.Services;

namespace TravelBookingSystem.Controllers;

[ApiController]
[Route("api/bookings")]
[Authorize]
public class BookingsController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly BookingService _bookingService;
    private readonly UserManager<ApplicationUser> _userManager;

    public BookingsController(
        ApplicationDbContext context,
        BookingService bookingService,
        UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _bookingService = bookingService;
        _userManager = userManager;
    }

    [HttpPost]
    public async Task<IActionResult> CreateBooking(
        [FromBody] CreateBookingRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _userManager.GetUserId(User);

        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        try
        {
            var booking = await _bookingService.CreateBookingAsync(
                userId,
                request.TravelId,
                request.PersonCount,
                cancellationToken);

            return CreatedAtAction(
                nameof(GetBooking),
                new { id = booking.Id },
                new
                {
                    booking.Id,
                    booking.BookingNumber,
                    booking.TravelId,
                    booking.PersonCount,
                    booking.TotalPrice,
                    Status = booking.Status.ToString(),
                    booking.CreatedAt
                });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("my")]
    public async Task<IActionResult> GetMyBookings(
        CancellationToken cancellationToken)
    {
        var userId = _userManager.GetUserId(User);

        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        var bookings = await _context.Bookings
            .AsNoTracking()
            .Include(b => b.Travel)
            .Where(b => b.UserId == userId)
            .OrderByDescending(b => b.CreatedAt)
            .Select(b => new
            {
                b.Id,
                b.BookingNumber,
                b.TravelId,
                TravelTitle = b.Travel.Title,
                b.PersonCount,
                b.TotalPrice,
                Status = b.Status.ToString(),
                b.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return Ok(bookings);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetBooking(
        int id,
        CancellationToken cancellationToken)
    {
        var userId = _userManager.GetUserId(User);

        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        var booking = await _context.Bookings
            .AsNoTracking()
            .Include(b => b.Travel)
            .FirstOrDefaultAsync(
                b => b.Id == id && b.UserId == userId,
                cancellationToken);

        if (booking == null)
            return NotFound(new { message = "Booking not found." });

        return Ok(new
        {
            booking.Id,
            booking.BookingNumber,
            booking.TravelId,
            TravelTitle = booking.Travel.Title,
            booking.PersonCount,
            booking.TotalPrice,
            Status = booking.Status.ToString(),
            booking.CreatedAt
        });
    }

    [HttpPut("{id:int}/cancel")]
    public async Task<IActionResult> CancelBooking(
        int id,
        CancellationToken cancellationToken)
    {
        var userId = _userManager.GetUserId(User);

        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        var booking = await _context.Bookings
            .FirstOrDefaultAsync(
                b => b.Id == id && b.UserId == userId,
                cancellationToken);

        if (booking == null)
            return NotFound(new { message = "Booking not found." });

        if (booking.Status == BookingStatus.Cancelled)
            return BadRequest(new { message = "Booking is already cancelled." });

        if (booking.Status == BookingStatus.Completed)
            return BadRequest(new { message = "Completed bookings cannot be cancelled." });

        booking.Status = BookingStatus.Cancelled;

        await _context.SaveChangesAsync(cancellationToken);

        return Ok(new
        {
            message = "Booking successfully cancelled.",
            booking.Id,
            booking.BookingNumber,
            Status = booking.Status.ToString()
        });
    }

    // A client can edit only their own booking while it is Pending.
    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateBooking(
        int id,
        [FromBody] UpdateBookingRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _userManager.GetUserId(User);

        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        try
        {
            var booking = await _bookingService.UpdateBookingAsync(
                userId,
                id,
                request.PersonCount,
                cancellationToken);

            if (booking == null)
                return NotFound(new { message = "Booking not found." });

            return Ok(new
            {
                message = "Booking successfully updated.",
                booking.Id,
                booking.BookingNumber,
                booking.TravelId,
                booking.PersonCount,
                booking.TotalPrice,
                Status = booking.Status.ToString(),
                booking.CreatedAt
            });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // Only users in the Admin role can confirm bookings.
    [Authorize(Roles = "Admin")]
    [HttpPut("{id:int}/confirm")]
    public async Task<IActionResult> ConfirmBooking(
        int id,
        CancellationToken cancellationToken)
    {
        try
        {
            var booking = await _bookingService.ConfirmBookingAsync(
                id,
                cancellationToken);

            if (booking == null)
                return NotFound(new { message = "Booking not found." });

            return Ok(new
            {
                message = "Booking successfully confirmed.",
                booking.Id,
                booking.BookingNumber,
                booking.TravelId,
                booking.PersonCount,
                booking.TotalPrice,
                Status = booking.Status.ToString(),
                booking.CreatedAt
            });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    [HttpGet("availability/{travelId:int}")]
    public async Task<IActionResult> CheckAvailability(
        int travelId,
        [FromQuery] int personCount = 1,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var availability =
                await _bookingService.CheckAvailabilityAsync(
                    travelId,
                    personCount,
                    cancellationToken);

            return Ok(availability);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}

public class CreateBookingRequest
{
    [Range(1, int.MaxValue)]
    public int TravelId { get; set; }

    [Range(1, 100)]
    public int PersonCount { get; set; }
}


public class UpdateBookingRequest
{
    [Range(1, 100)]
    public int PersonCount { get; set; }
}
