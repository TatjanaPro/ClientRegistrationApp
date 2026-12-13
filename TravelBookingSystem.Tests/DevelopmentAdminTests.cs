using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TravelBookingSystem.Data;
using TravelBookingSystem.DevelopmentAdmin;
using TravelBookingSystem.Models;
using TravelBookingSystem.Services;
using Xunit;

namespace TravelBookingSystem.Tests;

public sealed class DevelopmentAdminTests
{
    [Theory]
    [InlineData("Production", "Server=localhost;Database=travel_booking_db;")]
    [InlineData("Staging", "Server=localhost;Database=travel_booking_db;")]
    [InlineData("Development", "Server=localhost;Database=other_db;")]
    [InlineData("Development", "Server=remote.example;Database=travel_booking_db;")]
    public void Provisioning_rejects_unapproved_environment_or_database(string environment, string connection)
        => Assert.Throws<InvalidOperationException>(() => DevelopmentAdminProvisioner.ValidateTarget(environment, connection));

    [Fact]
    public void Provisioning_accepts_only_explicit_local_development_target()
        => DevelopmentAdminProvisioner.ValidateTarget("Development", "Server=localhost;Database=travel_booking_db;");

    [Fact]
    public async Task Provisioning_creates_Admin_and_preserves_existing_Client()
    {
        using var factory = new RegistrationFactory();
        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var existing = new ApplicationUser { UserName = "client@example.com", Email = "client@example.com" };
        Assert.True((await users.CreateAsync(existing, "ClientPass1!")).Succeeded);
        Assert.True((await users.AddToRoleAsync(existing, "Client")).Succeeded);
        var originalHash = existing.PasswordHash;
        Assert.True((await new DevelopmentAdminProvisioner(db, users, roles).CreateAsync("TestAdminPass1!")).Succeeded);
        var admin = (await users.FindByEmailAsync(DevelopmentAdminProvisioner.Email))!;
        Assert.Equal(new[] { "Admin" }, await users.GetRolesAsync(admin));
        Assert.True(await users.CheckPasswordAsync(admin, "TestAdminPass1!"));
        db.ChangeTracker.Clear();
        existing = (await users.FindByEmailAsync("client@example.com"))!;
        Assert.Equal(originalHash, existing.PasswordHash);
        Assert.Equal(new[] { "Client" }, await users.GetRolesAsync(existing));
    }

    [Fact]
    public async Task Existing_account_is_never_promoted_or_password_reset()
    {
        using var factory = new RegistrationFactory();
        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = new ApplicationUser { UserName = DevelopmentAdminProvisioner.Email, Email = DevelopmentAdminProvisioner.Email };
        Assert.True((await users.CreateAsync(user, "OriginalPass1!")).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, "Client")).Succeeded);
        var hash = user.PasswordHash;
        var provisioner = new DevelopmentAdminProvisioner(db, users,
            scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>());
        var result = await provisioner.CreateAsync("DifferentPass1!");
        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, error => error.Code == "AccountExists");
        db.ChangeTracker.Clear();
        user = (await users.FindByEmailAsync(DevelopmentAdminProvisioner.Email))!;
        Assert.Equal(hash, user.PasswordHash);
        Assert.Equal(new[] { "Client" }, await users.GetRolesAsync(user));
    }

    [Theory]
    [InlineData(false, "weak")]
    [InlineData(true, "ValidTestPass1!")]
    public async Task Invalid_password_or_role_failure_leaves_no_account(bool failAssignment, string password)
    {
        using var factory = new RegistrationFactory(failAssignmentResult: failAssignment);
        using var client = factory.CreateClient();
        using (var scope = factory.Services.CreateScope())
        {
            var provisioner = new DevelopmentAdminProvisioner(
                scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),
                scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(),
                scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>());
            Assert.False((await provisioner.CreateAsync(password)).Succeeded);
        }
        using var check = factory.Services.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Users.AnyAsync());
        Assert.False(await db.UserRoles.AnyAsync());
    }

    [Fact]
    public async Task Startup_ignores_configured_Admin_email_and_never_promotes_existing_user()
    {
        using var original = new RegistrationFactory();
        using var factory = original.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["Admin:Email"] = DevelopmentAdminProvisioner.Email })));
        using var client = factory.CreateClient();
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = DevelopmentAdminProvisioner.Email, Email = DevelopmentAdminProvisioner.Email };
            Assert.True((await users.CreateAsync(user, "OriginalPass1!")).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, "Client")).Succeeded);
        }
        await new RoleSeedingService(factory.Services.GetRequiredService<IServiceScopeFactory>()).StartAsync(default);
        using var check = factory.Services.CreateScope();
        var manager = check.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Equal(new[] { "Client" }, await manager.GetRolesAsync((await manager.FindByEmailAsync(DevelopmentAdminProvisioner.Email))!));
    }
}
