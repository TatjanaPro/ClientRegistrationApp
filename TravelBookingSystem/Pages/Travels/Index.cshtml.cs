using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Contracts;
using TravelBookingSystem.Data;
using TravelBookingSystem.Services;

namespace TravelBookingSystem.Pages.Travels;

public class IndexModel(ApplicationDbContext db) : PageModel
{
    [BindProperty(Name = "Filter", SupportsGet = true)]
    public BrowseTravelsQuery? SubmittedFilter { get; set; }

    public BrowseTravelsQuery Filter => SubmittedFilter ??= new();

    public IList<CatalogOffer> Offers { get; private set; } = new List<CatalogOffer>();
    public IList<string> TravelTypes { get; private set; } = new List<string>();
    public bool HasUpcomingTravels { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var upcoming = TravelCatalogQueries.Upcoming(db);
        HasUpcomingTravels = await upcoming.AnyAsync(cancellationToken);
        // Include existing values as well as the types offered by the teammate's create/edit forms.
        var storedTypes = await upcoming.Select(t => t.TravelType).Distinct().ToListAsync(cancellationToken);
        TravelTypes = new[] { "Adventure", "Beach Holiday", "City Break", "Cultural", "Other" }
            .Concat(storedTypes).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().OrderBy(t => t).ToList();
        if (Filter.MinPrice is { } min && decimal.Round(min, 2) != min)
            ModelState.AddModelError("Filter.MinPrice", "Minimum price can have at most 2 decimal places.");
        if (Filter.MaxPrice is { } max && decimal.Round(max, 2) != max)
            ModelState.AddModelError("Filter.MaxPrice", "Maximum price can have at most 2 decimal places.");
        if (!ModelState.IsValid) return;
        Offers = await TravelCatalogQueries.WithAvailability(TravelCatalogQueries.Filter(upcoming, Filter, partialDestination: true)
            .OrderBy(t => t.StartDate).ThenBy(t => t.Id)).ToListAsync(cancellationToken);
    }
}
