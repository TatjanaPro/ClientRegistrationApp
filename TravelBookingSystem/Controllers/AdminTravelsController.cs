using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Contracts;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;

namespace TravelBookingSystem.Controllers;

/// <summary>
/// Travel management for administrators. Cookie session + Admin role required;
/// every state-changing request must carry a valid X-CSRF-TOKEN header.
/// Unlike the public catalogue, admins see inactive and past travels too.
/// </summary>
[ApiController]
[Route("api/admin/travels")]
[Authorize(Policy = "CookieSession", Roles = "Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminTravelsController(
    ApplicationDbContext context,
    IAntiforgery antiforgery,
    ILogger<AdminTravelsController> logger) : ControllerBase
{
    private const int MaxPageSize = 100;

    private static readonly Expression<Func<Travel, AdminTravelResponse>> ToResponse = t =>
        new AdminTravelResponse(
            t.Id, t.Title, t.Destination, t.Description, t.TravelType,
            t.StartDate, t.EndDate, t.PricePerPerson, t.Capacity, t.ImageUrl,
            t.IsActive, t.Bookings.Count);

    private static readonly Func<Travel, AdminTravelResponse> ToResponseInMemory = ToResponse.Compile();

    [HttpGet]
    [ProducesResponseType<PagedResponse<AdminTravelResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<AdminTravelResponse>>> ListTravels(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (page is < 1 or > 10_000 || pageSize is < 1 or > MaxPageSize)
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["Paging"] = [$"page must be 1-10000 and pageSize must be 1-{MaxPageSize}."]
            }));

        var totalCount = await context.Travels.CountAsync(cancellationToken);
        var items = await context.Travels
            .AsNoTracking()
            .OrderByDescending(t => t.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(ToResponse)
            .ToListAsync(cancellationToken);

        return Ok(new PagedResponse<AdminTravelResponse>(
            items, page, pageSize, totalCount, (int)Math.Ceiling(totalCount / (double)pageSize)));
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType<AdminTravelResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminTravelResponse>> GetTravel(int id, CancellationToken cancellationToken)
    {
        var travel = await context.Travels
            .AsNoTracking()
            .Where(t => t.Id == id)
            .Select(ToResponse)
            .FirstOrDefaultAsync(cancellationToken);

        return travel is null ? NotFound() : Ok(travel);
    }

    [HttpPost]
    [ProducesResponseType<AdminTravelResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateTravel(SaveTravelRequest request, CancellationToken cancellationToken)
    {
        if (await AntiforgeryFailed()) return InvalidAntiforgery();

        if (request.StartDate!.Value.Date < DateTime.UtcNow.Date)
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                [nameof(SaveTravelRequest.StartDate)] = ["startDate cannot be in the past for a new travel."]
            }));

        var travel = new Travel();
        Apply(request, travel);
        context.Travels.Add(travel);

        if (!await TrySave(cancellationToken)) return Unavailable();

        return CreatedAtAction(nameof(GetTravel), new { id = travel.Id },
            ToResponseInMemory(travel));
    }

    [HttpPut("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateTravel(int id, SaveTravelRequest request, CancellationToken cancellationToken)
    {
        if (await AntiforgeryFailed()) return InvalidAntiforgery();

        var travel = await context.Travels.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (travel is null) return NotFound();

        // Capacity cannot drop below the number of travellers already booked on this travel.
        var bookedTravellers = await context.Travellers
            .CountAsync(tr => tr.Booking.TravelId == id, cancellationToken);
        if (request.Capacity!.Value < bookedTravellers)
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: $"Capacity cannot be lower than the {bookedTravellers} travellers already booked.");

        Apply(request, travel);

        if (!await TrySave(cancellationToken)) return Unavailable();
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteTravel(int id, CancellationToken cancellationToken)
    {
        if (await AntiforgeryFailed()) return InvalidAntiforgery();

        var travel = await context.Travels.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (travel is null) return NotFound();

        // The Bookings FK cascades, so deleting a booked travel would silently delete
        // customers' bookings and travellers. Require deactivation instead.
        if (await context.Bookings.AnyAsync(b => b.TravelId == id, cancellationToken))
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "This travel has bookings and cannot be deleted. Set isActive to false to hide it instead.");

        context.Travels.Remove(travel);

        if (!await TrySave(cancellationToken)) return Unavailable();
        return NoContent();
    }

    private static void Apply(SaveTravelRequest request, Travel travel)
    {
        travel.Title = request.Title.Trim();
        travel.Destination = request.Destination.Trim();
        travel.Description = request.Description?.Trim() ?? string.Empty;
        travel.TravelType = request.TravelType.Trim();
        travel.StartDate = request.StartDate!.Value;
        travel.EndDate = request.EndDate!.Value;
        travel.PricePerPerson = request.PricePerPerson!.Value;
        travel.Capacity = request.Capacity!.Value;
        travel.ImageUrl = request.ImageUrl?.Trim() ?? string.Empty;
        travel.IsActive = request.IsActive;
    }

    private async Task<bool> AntiforgeryFailed()
    {
        try
        {
            await antiforgery.ValidateRequestAsync(HttpContext);
            return false;
        }
        catch (AntiforgeryValidationException)
        {
            return true;
        }
    }

    private ObjectResult InvalidAntiforgery() => Problem(statusCode: StatusCodes.Status400BadRequest,
        title: "A valid antiforgery token is required.");

    private async Task<bool> TrySave(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is DbUpdateException or DbException)
        {
            logger.LogWarning(exception, "Travel changes could not be saved.");
            return false;
        }
    }

    private ObjectResult Unavailable() => Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Travel changes are temporarily unavailable. Please try again.");
}
