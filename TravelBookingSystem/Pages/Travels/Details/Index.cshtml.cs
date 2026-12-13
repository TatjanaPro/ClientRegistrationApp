using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;

namespace TravelBookingSystem.Pages.Travels.Details;

public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _context;

    public IndexModel(ApplicationDbContext context)
    {
        _context = context;
    }

    public Travel? Travel { get; set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Travel = await _context.Travels
            .FirstOrDefaultAsync(t => t.Id == id && t.IsActive);

        if (Travel == null)
        {
            return NotFound();
        }

        return Page();
    }
}