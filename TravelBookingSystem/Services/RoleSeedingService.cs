using Microsoft.AspNetCore.Identity;
using TravelBookingSystem.Models;

namespace TravelBookingSystem.Services;

public sealed class RoleSeedingService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();

        var roles = scope.ServiceProvider
            .GetRequiredService<RoleManager<IdentityRole>>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        foreach (var name in new[] { "Client", "Admin" })
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!await roles.RoleExistsAsync(name))
            {
                var result = await roles.CreateAsync(new IdentityRole(name));

                if (!result.Succeeded)
                    throw new InvalidOperationException(
                        "Required application roles could not be initialized.");
            }
        }

        var adminEmail = configuration["Admin:Email"];

        if (!string.IsNullOrWhiteSpace(adminEmail))
        {
            var admin = await users.FindByEmailAsync(adminEmail);

            if (admin != null &&
                !await users.IsInRoleAsync(admin, "Admin"))
            {
                var result = await users.AddToRoleAsync(admin, "Admin");

                if (!result.Succeeded)
                    throw new InvalidOperationException(
                        "Admin role could not be assigned.");
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
        => Task.CompletedTask;
}