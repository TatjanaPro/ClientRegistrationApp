using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using Microsoft.AspNetCore.Authorization;

namespace TravelBookingSystem.Pages.Admin.Travels.Edit;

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

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var travel = await _context.Travels.FindAsync(id);

        if (travel == null)
        {
            return NotFound();
        }

        Travel = travel;

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        if (id != Travel.Id)
        {
            return BadRequest();
        }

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

        var existingTravel = await _context.Travels.FindAsync(id);

        if (existingTravel == null)
        {
            return NotFound();
        }

        existingTravel.Title = Travel.Title;
        existingTravel.Destination = Travel.Destination;
        existingTravel.Description = Travel.Description;
        existingTravel.TravelType = Travel.TravelType;
        existingTravel.ImageUrl = Travel.ImageUrl;
        existingTravel.StartDate = Travel.StartDate;
        existingTravel.EndDate = Travel.EndDate;
        existingTravel.PricePerPerson = Travel.PricePerPerson;
        existingTravel.Capacity = Travel.Capacity;

        await _context.SaveChangesAsync();

        return RedirectToPage("/Admin/Travels/Index");
    }
}