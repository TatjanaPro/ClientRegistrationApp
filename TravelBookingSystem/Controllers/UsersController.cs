using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelBookingSystem.Contracts;
using TravelBookingSystem.Services;

namespace TravelBookingSystem.Controllers;

[ApiController]
[Route("api/users")]
[Authorize(Policy = "CookieSession")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class UsersController(
    ProfileService profiles,
    IAntiforgery antiforgery) : ControllerBase
{
    [HttpPut("me")]
    public async Task<IActionResult> UpdateProfile(UpdateProfileRequest request)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "A valid antiforgery token is required.");
        }

        var result = await profiles.UpdateAsync(User, request);
        return result switch
        {
            ProfileUpdateStatus.Success => NoContent(),
            ProfileUpdateStatus.UserMissing => Unauthorized(),
            ProfileUpdateStatus.EmailConflict => EmailConflict(),
            ProfileUpdateStatus.ConcurrencyConflict => Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Your profile changed. Reload it and try again."),
            ProfileUpdateStatus.Unavailable => UpdateUnavailable(),
            _ => BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["Profile"] = ["Profile could not be updated. Check your details."]
            }))
        };
    }

    private ObjectResult EmailConflict() => Problem(statusCode: StatusCodes.Status409Conflict,
        title: "An account with this email already exists.");

    private ObjectResult UpdateUnavailable() => Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Profile updates are temporarily unavailable. Please try again.");
}
