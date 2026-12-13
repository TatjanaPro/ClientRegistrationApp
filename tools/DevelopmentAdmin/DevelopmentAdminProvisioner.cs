using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using MySqlConnector;

namespace TravelBookingSystem.DevelopmentAdmin;

public sealed class DevelopmentAdminProvisioner(
    ApplicationDbContext db, UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles)
{
    public const string Email = "admin@travelbooking.com";

    public static void ValidateTarget(string environment, string connectionString)
    {
        if (environment != "Development")
            throw new InvalidOperationException("Provisioning requires the Development environment.");
        var target = new MySqlConnectionStringBuilder(connectionString);
        if (target.Database != "travel_booking_db" ||
            !(target.Server is "localhost" or "127.0.0.1" or "::1" || Path.IsPathRooted(target.Server)))
            throw new InvalidOperationException("Provisioning requires local travel_booking_db.");
    }

    public async Task<IdentityResult> CreateAsync(string password)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        // Check both identifiers; never reset, promote or otherwise modify an existing account.
        if (await users.FindByEmailAsync(Email) is not null || await users.FindByNameAsync(Email) is not null)
            return IdentityResult.Failed(new IdentityError { Code = "AccountExists", Description = "Account already exists; no changes made." });

        if (!await roles.RoleExistsAsync("Admin"))
        {
            var roleResult = await roles.CreateAsync(new IdentityRole("Admin"));
            if (!roleResult.Succeeded) return roleResult;
        }

        var user = new ApplicationUser
        {
            UserName = Email, Email = Email, FirstName = "Local", LastName = "Administrator"
        };
        var creation = await users.CreateAsync(user, password);
        if (!creation.Succeeded) return creation;
        var assignment = await users.AddToRoleAsync(user, "Admin");
        if (!assignment.Succeeded) return assignment;
        await transaction.CommitAsync();
        return IdentityResult.Success;
    }
}
