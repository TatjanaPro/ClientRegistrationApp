using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Contracts;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using TravelBookingSystem.Services;

namespace TravelBookingSystem.Pages.Travels;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class BookModel(ApplicationDbContext db, BookingService bookings, ILogger<BookModel> logger) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public int Id { get; set; }

    [BindProperty(SupportsGet = true), Range(1, 100)]
    public int PersonCount { get; set; } = 1;

    [BindProperty]
    public List<BookingTravellerInput> Travellers { get; set; } = [];

    public Travel Travel { get; private set; } = null!;
    public int AvailablePlaces { get; private set; }
    public decimal TotalPrice => PersonCount is >= 1 and <= 100
        ? bookings.CalculateTotalPrice(Travel.PricePerPerson, PersonCount) : 0;

    private async Task<bool> IsSignedInAsync()
    {
        var result = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!result.Succeeded) return false;
        HttpContext.User = result.Principal!;
        return true;
    }

    private IActionResult LoginRedirect() => RedirectToPage("/Login/Index", new
    {
        returnUrl = Url.Page("/Travels/Book", new { id = Id, personCount = PersonCount })
    });

    private async Task<bool> LoadTravelAsync(CancellationToken cancellationToken)
    {
        var travel = await db.Travels.AsNoTracking().FirstOrDefaultAsync(t => t.Id == Id && t.IsActive
            && t.StartDate >= DateTime.UtcNow.Date, cancellationToken);
        if (travel is null) return false;
        Travel = travel;
        var reserved = await db.Bookings.Where(b => b.TravelId == Id &&
            (b.Status == BookingStatus.Pending || b.Status == BookingStatus.Confirmed))
            .SumAsync(b => (int?)b.PersonCount, cancellationToken) ?? 0;
        AvailablePlaces = Math.Max(0, travel.Capacity - reserved);
        return true;
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (!await IsSignedInAsync()) return LoginRedirect();
        if (!await LoadTravelAsync(cancellationToken)) return NotFound();
        if (PersonCount > AvailablePlaces)
            ModelState.AddModelError(nameof(PersonCount), "Not enough available places. Select fewer passengers.");
        if (PersonCount is >= 1 and <= 100)
            Travellers = Enumerable.Range(0, PersonCount).Select(_ => new BookingTravellerInput()).ToList();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!await IsSignedInAsync()) return LoginRedirect();
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return Unauthorized();
        if (!await LoadTravelAsync(cancellationToken)) return NotFound();
        if (Travellers.Count != PersonCount)
            ModelState.AddModelError("Travellers", "Provide traveller information for every passenger.");
        if (PersonCount > AvailablePlaces)
            ModelState.AddModelError(nameof(PersonCount), "Not enough available places. Select fewer passengers.");
        if (!ModelState.IsValid) return Redisplay();
        try
        {
            var booking = await bookings.CreateBookingWithTravellersAsync(userId, Id, PersonCount, Travellers, cancellationToken);
            return RedirectToPage("/Bookings/Confirmation", new { id = booking.Id });
        }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException exception) when (exception.Message is
            "This travel is not active." or "This travel has already started." or "Not enough available seats.")
        { ModelState.AddModelError(string.Empty, exception.Message); }
        catch (Exception exception) when (exception is DbUpdateException or DbException)
        {
            logger.LogWarning(exception, "Customer booking could not be saved.");
            ModelState.AddModelError(string.Empty, "Booking could not be saved. Please try again.");
        }
        // A failed transaction may leave tracked entities, but must never persist them on redisplay.
        db.ChangeTracker.Clear();
        await LoadTravelAsync(cancellationToken);
        return Redisplay();
    }

    private PageResult Redisplay()
    {
        if (PersonCount is >= 1 and <= 100)
            while (Travellers.Count < PersonCount) Travellers.Add(new BookingTravellerInput());
        return Page();
    }
}
