using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using Microsoft.AspNetCore.Authorization;



namespace TravelBookingSystem.Pages.Admin.Travels;

[Authorize(Roles = "Admin")]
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
            .OrderBy(t => t.StartDate)
            .ToListAsync();
    }
    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var travel = await _context.Travels.FindAsync(id);

        if (travel == null)
        {
            return NotFound();
        }

        _context.Travels.Remove(travel);
        await _context.SaveChangesAsync();

        return RedirectToPage("/Admin/Travels/Index");
    }
}

