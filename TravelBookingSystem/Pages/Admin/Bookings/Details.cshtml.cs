using System.Data.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using TravelBookingSystem.Services;

namespace TravelBookingSystem.Pages.Admin.Bookings;

[Authorize(Policy = "CookieSession", Roles = "Admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class DetailsModel(ApplicationDbContext db, BookingService bookings, ILogger<DetailsModel> logger) : PageModel
{
    public Booking Booking { get; private set; } = null!;
    public bool CanConfirm => Booking.Status == BookingStatus.Pending && Booking.Travel.IsActive;

    [TempData]
    public string? StatusMessage { get; set; }

    private async Task<bool> LoadAsync(int id, CancellationToken cancellationToken)
    {
        var booking = await db.Bookings.AsNoTracking().Include(b => b.User).Include(b => b.Travel)
            .Include(b => b.Travellers).FirstOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (booking is null) return false;
        Booking = booking;
        return true;
    }

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken)
        => await LoadAsync(id, cancellationToken) ? Page() : NotFound();

    public async Task<IActionResult> OnPostConfirmAsync(int id, CancellationToken cancellationToken)
    {
        try
        {
            if (await bookings.ConfirmBookingAsync(id, cancellationToken) is null) return NotFound();
            StatusMessage = "Booking successfully confirmed.";
            return RedirectToPage(new { id });
        }
        catch (InvalidOperationException exception) when (exception.Message is
            "Only pending bookings can be confirmed." or "Bookings for inactive travel cannot be confirmed.")
        {
            ModelState.AddModelError(string.Empty, exception.Message);
        }
        catch (Exception exception) when (exception is DbUpdateException or DbException)
        {
            logger.LogWarning(exception, "Admin booking confirmation could not be saved.");
            ModelState.AddModelError(string.Empty, "Confirmation could not be saved. Please try again.");
        }
        db.ChangeTracker.Clear();
        if (!await LoadAsync(id, cancellationToken)) return NotFound();
        return Page();
    }
}
