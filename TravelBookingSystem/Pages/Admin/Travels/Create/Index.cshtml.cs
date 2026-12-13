using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using Microsoft.AspNetCore.Authorization;

namespace TravelBookingSystem.Pages.Admin.Travels.Create;

[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _context;

    public IndexModel(ApplicationDbContext context)
    {
        _context = context;
    }

    [BindProperty]
    public Travel Travel { get; set; } = new();

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Console.WriteLine("ONPOSTASYNC IS WORKING!");

        if (Travel.EndDate <= Travel.StartDate)
        {
            ModelState.AddModelError(
                "Travel.EndDate",
                "End date must be after start date.");
        }

        if (Travel.PricePerPerson <= 0)
        {
            ModelState.AddModelError(
                "Travel.PricePerPerson",
                "Price must be greater than zero.");
        }

        if (Travel.Capacity <= 0)
        {
            ModelState.AddModelError(
                "Travel.Capacity",
                "Capacity must be greater than zero.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        Travel.IsActive = true;

        _context.Travels.Add(Travel);

        await _context.SaveChangesAsync();

        return RedirectToPage("/Admin/Travels/Index");
    }
}
