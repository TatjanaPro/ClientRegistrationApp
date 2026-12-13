using System.Linq.Expressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Contracts;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using TravelBookingSystem.Services;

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
        var travels = TravelCatalogQueries.Filter(Browsable(), query);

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

    private IQueryable<Travel> Browsable() => TravelCatalogQueries.Upcoming(_context);
}
