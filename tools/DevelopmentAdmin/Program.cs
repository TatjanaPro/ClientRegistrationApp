using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;

namespace TravelBookingSystem.DevelopmentAdmin;

public static class AdminTool
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 2 || args[0] != "--environment" || args[1] != "Development")
        {
            Console.Error.WriteLine("Run from the repository root with: --environment Development");
            return 1;
        }

        try
        {
            var project = Path.Combine(Directory.GetCurrentDirectory(), "TravelBookingSystem");
            var configuration = new ConfigurationBuilder().SetBasePath(project)
                .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", optional: true)
                .AddUserSecrets(typeof(ApplicationUser).Assembly, optional: true)
                .AddEnvironmentVariables().Build();
            var connectionString = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("DefaultConnection is not configured.");
            DevelopmentAdminProvisioner.ValidateTarget(args[1], connectionString);

            var services = new ServiceCollection();
            services.AddLogging(logging => logging.ClearProviders());
            services.AddDbContext<ApplicationDbContext>(options => options.UseMySql(connectionString,
                new MySqlServerVersion(new Version(8, 1, 0))));
            services.AddIdentityCore<ApplicationUser>(options =>
            {
                // Match the application's current Identity policy.
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.SignIn.RequireConfirmedEmail = false;
                options.SignIn.RequireConfirmedAccount = false;
            }).AddRoles<IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>();
            services.AddScoped<DevelopmentAdminProvisioner>();
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            if (await users.FindByEmailAsync(DevelopmentAdminProvisioner.Email) is not null ||
                await users.FindByNameAsync(DevelopmentAdminProvisioner.Email) is not null)
            {
                Console.WriteLine("Account already exists; no changes made.");
                return 1;
            }
            if (Console.IsInputRedirected || Console.IsOutputRedirected)
            {
                Console.Error.WriteLine("An interactive local terminal is required. Passwords cannot be supplied through arguments or pipes.");
                return 1;
            }

            Console.WriteLine("Create admin@travelbooking.com with Admin role in local travel_booking_db.");
            Console.WriteLine("Password: at least 8 characters, uppercase, lowercase, digit and special character.");
            var password = ReadPassword("Password: ");
            var confirmation = ReadPassword("Confirm password: ");
            if (password != confirmation)
            {
                Console.Error.WriteLine("Passwords do not match; no changes made.");
                return 1;
            }

            var result = await scope.ServiceProvider.GetRequiredService<DevelopmentAdminProvisioner>().CreateAsync(password);
            if (!result.Succeeded)
            {
                // Codes identify policy/existing-account failures without printing user data or secrets.
                Console.Error.WriteLine("Provisioning failed; no changes committed. Identity codes: " +
                    string.Join(", ", result.Errors.Select(error => error.Code)));
                return 1;
            }
            var admin = await users.FindByEmailAsync(DevelopmentAdminProvisioner.Email);
            if (admin is null || !await users.IsInRoleAsync(admin, "Admin"))
                throw new InvalidOperationException("Post-provisioning verification failed.");
            Console.WriteLine("Verified: admin@travelbooking.com exists and has the Admin role.");
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled; no provisioning was performed.");
            return 1;
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Provisioning stopped. Check local configuration and database availability. No automatic password reset or retry was performed.");
            return 1;
        }
    }

    private static string ReadPassword(string prompt)
    {
        Console.Write(prompt);
        var value = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); return value.ToString(); }
            if (key.Key == ConsoleKey.Escape) throw new OperationCanceledException();
            if (key.Key == ConsoleKey.Backspace) { if (value.Length > 0) value.Length--; }
            else if (!char.IsControl(key.KeyChar) && value.Length < 128) value.Append(key.KeyChar);
        }
    }
}
