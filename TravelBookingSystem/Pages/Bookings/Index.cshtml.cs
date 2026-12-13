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
public class IndexModel(ApplicationDbContext db) : PageModel
{
    public IList<Booking> Bookings { get; private set; } = new List<Booking>();

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        Bookings = await db.Bookings.AsNoTracking().Include(b => b.Travel)
            .Where(b => b.UserId == userId).OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id)
            .ToListAsync(cancellationToken);
    }
}
