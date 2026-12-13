using System.Data.Common;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using TravelBookingSystem.Contracts;
using TravelBookingSystem.Models;

namespace TravelBookingSystem.Services;

public enum ProfileUpdateStatus { Success, UserMissing, EmailConflict, ConcurrencyConflict, InvalidInput, Unavailable }

public sealed class ProfileService(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn)
{
    public async Task<ProfileUpdateStatus> UpdateAsync(ClaimsPrincipal principal, UpdateProfileRequest request)
    {
        try
        {
            var user = await users.GetUserAsync(principal);
            if (user is null) return ProfileUpdateStatus.UserMissing;
            var email = request.Email.Trim();
            var phone = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();
            if (!string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase)) user.EmailConfirmed = false;
            if (user.PhoneNumber != phone) user.PhoneNumberConfirmed = false;
            user.FirstName = request.FirstName.Trim();
            user.LastName = request.LastName.Trim();
            user.Email = email;
            user.UserName = email;
            user.PhoneNumber = phone;
            // One Identity update validates uniqueness, normalizes identifiers and saves all fields together.
            var result = await users.UpdateAsync(user);
            if (!result.Succeeded)
            {
                if (result.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
                    return ProfileUpdateStatus.EmailConflict;
                if (result.Errors.Any(e => e.Code == "ConcurrencyFailure"))
                    return ProfileUpdateStatus.ConcurrencyConflict;
                return ProfileUpdateStatus.InvalidInput;
            }
            await signIn.RefreshSignInAsync(user);
            return ProfileUpdateStatus.Success;
        }
        catch (DbUpdateException exception) when (exception.InnerException is MySqlException { Number: 1062 })
        { return ProfileUpdateStatus.EmailConflict; }
        catch (DbUpdateException) { return ProfileUpdateStatus.Unavailable; }
        catch (DbException) { return ProfileUpdateStatus.Unavailable; }
    }
}
