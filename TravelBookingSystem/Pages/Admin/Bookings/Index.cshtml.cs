using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;

namespace TravelBookingSystem.Pages.Admin.Bookings;

[Authorize(Policy = "CookieSession", Roles = "Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class IndexModel(ApplicationDbContext db) : PageModel
{
    [BindProperty(SupportsGet = true), StringLength(256)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true), EnumDataType(typeof(BookingStatus))]
    public BookingStatus? Status { get; set; }

    public IList<Booking> Bookings { get; private set; } = new List<Booking>();
    public bool HasFilters => !string.IsNullOrWhiteSpace(Search) || Status.HasValue;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return;
        var query = db.Bookings.AsNoTracking().Include(b => b.User).Include(b => b.Travel).AsQueryable();
        if (!string.IsNullOrWhiteSpace(Search))
        {
            var search = Search.Trim().ToLowerInvariant();
            query = query.Where(b => b.BookingNumber.ToLower().Contains(search) ||
                (b.User.Email != null && b.User.Email.ToLower().Contains(search)));
        }
        if (Status.HasValue) query = query.Where(b => b.Status == Status.Value);
        Bookings = await query.OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id).ToListAsync(cancellationToken);
    }
}
