using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using TravelBookingSystem.Contracts;
using TravelBookingSystem.Models;
using TravelBookingSystem.Services;

namespace TravelBookingSystem.Pages.Profile;

[Authorize(Policy = "CookieSession")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class IndexModel : PageModel
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ProfileService _profiles;

    public IndexModel(
        UserManager<ApplicationUser> userManager, ProfileService profiles)
    {
        _userManager = userManager;
        _profiles = profiles;
    }

    public ApplicationUser? CurrentUser { get; set; }

    [BindProperty]
    public UpdateProfileRequest Input { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        CurrentUser = await _userManager.GetUserAsync(User);
        if (CurrentUser is null) return Unauthorized();
        Input = new UpdateProfileRequest
        {
            FirstName = CurrentUser.FirstName, LastName = CurrentUser.LastName,
            Email = CurrentUser.Email ?? string.Empty, PhoneNumber = CurrentUser.PhoneNumber
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        CurrentUser = await _userManager.GetUserAsync(User);
        if (CurrentUser is null) return Unauthorized();
        if (!ModelState.IsValid) return Page();
        var result = await _profiles.UpdateAsync(User, Input);
        if (result == ProfileUpdateStatus.Success)
        {
            StatusMessage = "Your profile has been updated.";
            return RedirectToPage();
        }
        if (result == ProfileUpdateStatus.UserMissing) return Unauthorized();
        var field = result == ProfileUpdateStatus.EmailConflict ? "Input.Email" : string.Empty;
        ModelState.AddModelError(field, result switch
        {
            ProfileUpdateStatus.EmailConflict => "An account with this email already exists.",
            ProfileUpdateStatus.ConcurrencyConflict => "Your profile changed. Reload it and try again.",
            ProfileUpdateStatus.Unavailable => "Profile updates are temporarily unavailable. Please try again.",
            _ => "Profile could not be updated. Check your details."
        });
        return Page();
    }
}
