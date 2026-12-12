using System.Linq.Expressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Contracts;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;

namespace TravelBookingSystem.Controllers;

/// <summary>
/// Public, read-only travel catalogue. Only active travels that have not
/// started yet are visible; inactive or past travels return 404.
/// </summary>
[ApiController]
[Route("api/travels")]
[AllowAnonymous]
public sealed class TravelsController(ApplicationDbContext context) : ControllerBase
{
    private readonly ApplicationDbContext _context = context;

    private static readonly Expression<Func<Travel, TravelResponse>> ToResponse = t =>
        new TravelResponse(
            t.Id,
            t.Title,
            t.Destination,
            t.Description,
            t.TravelType,
            t.StartDate,
            t.EndDate,
            t.PricePerPerson,
            t.Capacity,
            t.ImageUrl);

    [HttpGet]
    [ProducesResponseType<PagedResponse<TravelResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResponse<TravelResponse>>> BrowseTravels(
        [FromQuery] BrowseTravelsQuery query,
        CancellationToken cancellationToken)
    {
        var travels = Browsable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            travels = travels.Where(t =>
                t.Title.Contains(search) || t.Destination.Contains(search));
        }

        if (!string.IsNullOrWhiteSpace(query.Destination))
        {
            var destination = query.Destination.Trim();
            travels = travels.Where(t => t.Destination == destination);
        }

        if (!string.IsNullOrWhiteSpace(query.TravelType))
        {
            var travelType = query.TravelType.Trim();
            travels = travels.Where(t => t.TravelType == travelType);
        }

        if (query.StartFrom is not null)
        {
            var startFrom = query.StartFrom.Value.Date;
            travels = travels.Where(t => t.StartDate >= startFrom);
        }

        if (query.StartTo is not null)
        {
            // Inclusive of the whole "startTo" day.
            var startBefore = query.StartTo.Value.Date.AddDays(1);
            travels = travels.Where(t => t.StartDate < startBefore);
        }

        if (query.MinPrice is not null)
        {
            var minPrice = query.MinPrice.Value;
            travels = travels.Where(t => t.PricePerPerson >= minPrice);
        }

        if (query.MaxPrice is not null)
        {
            var maxPrice = query.MaxPrice.Value;
            travels = travels.Where(t => t.PricePerPerson <= maxPrice);
        }

        var totalCount = await travels.CountAsync(cancellationToken);

        var items = await travels
            .OrderBy(t => t.StartDate)
            .ThenBy(t => t.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(ToResponse)
            .ToListAsync(cancellationToken);

        var totalPages = (int)Math.Ceiling(totalCount / (double)query.PageSize);

        return Ok(new PagedResponse<TravelResponse>(
            items, query.Page, query.PageSize, totalCount, totalPages));
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType<TravelResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TravelResponse>> GetTravel(
        int id,
        CancellationToken cancellationToken)
    {
        var travel = await Browsable()
            .Where(t => t.Id == id)
            .Select(ToResponse)
            .FirstOrDefaultAsync(cancellationToken);

        return travel is null ? NotFound() : Ok(travel);
    }

    private IQueryable<Travel> Browsable()
    {
        var today = DateTime.UtcNow.Date;
        return _context.Travels
            .AsNoTracking()
            .Where(t => t.IsActive && t.StartDate >= today);
    }
}
