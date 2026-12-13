using System.Data.Common;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using TravelBookingSystem.Services;

namespace TravelBookingSystem.Pages.Bookings;

[Authorize(Policy = "CookieSession")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class DetailsModel(ApplicationDbContext db, BookingService bookings, ILogger<DetailsModel> logger) : PageModel
{
    public Booking Booking { get; private set; } = null!;
    public bool CanCancel => BookingService.CanCancel(Booking.Status);

    [BindProperty]
    public bool ConfirmCancellation { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    private async Task<bool> LoadAsync(int id, CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var booking = await db.Bookings.AsNoTracking().Include(b => b.Travel).Include(b => b.Travellers)
            .FirstOrDefaultAsync(b => b.Id == id && b.UserId == userId, cancellationToken);
        if (booking is null) return false;
        Booking = booking;
        return true;
    }

    public async Task<IActionResult> OnGetAsync(int id, CancellationToken cancellationToken)
        => await LoadAsync(id, cancellationToken) ? Page() : NotFound();

    public async Task<IActionResult> OnPostCancelAsync(int id, CancellationToken cancellationToken)
    {
        if (!await LoadAsync(id, cancellationToken)) return NotFound();
        if (!ConfirmCancellation)
            ModelState.AddModelError(nameof(ConfirmCancellation), "Please confirm that you want to cancel this booking.");
        if (!CanCancel)
            ModelState.AddModelError(string.Empty, Booking.Status == BookingStatus.Cancelled
                ? "Booking is already cancelled." : "Completed bookings cannot be cancelled.");
        if (!ModelState.IsValid) return Page();
        try
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
            if (await bookings.CancelBookingAsync(userId, id, cancellationToken) is null) return NotFound();
            StatusMessage = "Booking successfully cancelled. Reserved places are available again.";
            return RedirectToPage(new { id });
        }
        catch (InvalidOperationException exception) when (exception.Message is
            "Booking is already cancelled." or "Completed bookings cannot be cancelled.")
        {
            ModelState.AddModelError(string.Empty, exception.Message);
        }
        catch (Exception exception) when (exception is DbUpdateException or DbException)
        {
            logger.LogWarning(exception, "Customer booking cancellation could not be saved.");
            ModelState.AddModelError(string.Empty, "Cancellation could not be saved. Please try again.");
        }
        db.ChangeTracker.Clear();
        if (!await LoadAsync(id, cancellationToken)) return NotFound();
        return Page();
    }
}
