using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;

namespace TravelBookingSystem.Pages.Travels;

public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _context;

    public IndexModel(ApplicationDbContext context)
    {
        _context = context;
    }

    public IList<Travel> Travels { get; set; } = new List<Travel>();

    public async Task OnGetAsync()
    {
        Travels = await _context.Travels
            .Where(t => t.IsActive)
            .OrderBy(t => t.StartDate)
            .ToListAsync();
    }
}
