using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using TravelBookingSystem.Services;

namespace TravelBookingSystem.Pages.Travels.Details;

public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _context;

    public IndexModel(ApplicationDbContext context)
    {
        _context = context;
    }

    public Travel? Travel { get; private set; }
    public int AvailablePlaces { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var offer = await TravelCatalogQueries.WithAvailability(TravelCatalogQueries.Upcoming(_context)
            .Where(t => t.Id == id)).FirstOrDefaultAsync();
        if (offer is null) return NotFound();
        Travel = offer.Travel;
        AvailablePlaces = offer.AvailablePlaces;

        return Page();
    }
}