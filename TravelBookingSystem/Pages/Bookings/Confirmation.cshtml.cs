using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;

namespace TravelBookingSystem.Pages.Bookings;

[Authorize(Policy = "CookieSession")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ConfirmationModel(ApplicationDbContext db) : PageModel
{
    public Booking Booking { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var booking = await db.Bookings.AsNoTracking().Include(b => b.Travel).Include(b => b.Travellers)
            .FirstOrDefaultAsync(b => b.Id == id && b.UserId == userId, cancellationToken);
        if (booking is null) return NotFound();
        Booking = booking;
        return Page();
    }
}
