using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;

namespace TravelBookingSystem.Pages.Profile;

[Authorize(Policy = "CookieSession")]
public class IndexModel : PageModel
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ApplicationDbContext _context;

    public IndexModel(
        UserManager<ApplicationUser> userManager,
        ApplicationDbContext context)
    {
        _userManager = userManager;
        _context = context;
    }

    public ApplicationUser? CurrentUser { get; set; }

    public IList<Booking> MyBookings { get; set; } = new List<Booking>();

    public async Task OnGetAsync()
    {
        CurrentUser = await _userManager.GetUserAsync(User);

        if (CurrentUser == null)
            return;

        MyBookings = await _context.Bookings
            .AsNoTracking()
            .Where(b => b.UserId == CurrentUser.Id)
            .OrderByDescending(b => b.CreatedAt)
            .Select(b => new Booking
             {
                  Id = b.Id,
                  BookingNumber = b.BookingNumber,
                  UserId = b.UserId,
                  TotalPrice = b.TotalPrice,
                  Status = b.Status,
                  CreatedAt = b.CreatedAt

             })
    .ToListAsync();
    }
}