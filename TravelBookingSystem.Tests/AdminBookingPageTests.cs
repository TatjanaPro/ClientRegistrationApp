using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using Xunit;

namespace TravelBookingSystem.Tests;

public sealed class AdminBookingPageTests
{
    private static HttpClient Client(WebApplicationFactory<Program> factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static async Task<HttpClient> SignIn(WebApplicationFactory<Program> factory, bool admin = true)
    {
        var client = Client(factory);
        var email = admin ? "admin@example.com" : "client@example.com";
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Test", lastName = "User", email,
            password = "StrongPass1!", confirmPassword = "StrongPass1!"
        })).StatusCode);
        if (admin)
        {
            using var scope = factory.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await users.AddToRoleAsync((await users.FindByEmailAsync(email))!, "Admin")).Succeeded);
        }
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login?useSessionCookies=true",
            new { email, password = "StrongPass1!" })).StatusCode);
        return client;
    }

    private static async Task<int> Seed(WebApplicationFactory<Program> factory, BookingStatus status = BookingStatus.Pending,
        string reference = "ADMIN-BK-1", string email = "alice@example.com", bool active = true)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var customer = await db.Users.FirstOrDefaultAsync(u => u.Email == email)
            ?? new ApplicationUser { FirstName = "Alice", LastName = "Customer", Email = email, UserName = email, PhoneNumber = "+37120000000" };
        var booking = new Booking
        {
            BookingNumber = reference, User = customer, PersonCount = 2, TotalPrice = 250m, Status = status,
            Travel = new Travel { Title = "Riga Weekend", Destination = "Riga", TravelType = "City Break", Capacity = 10,
                StartDate = DateTime.UtcNow.Date.AddDays(10), EndDate = DateTime.UtcNow.Date.AddDays(12), PricePerPerson = 125m, IsActive = active }
        };
        booking.Travellers.Add(new Traveller { FirstName = "First", LastName = "Passenger", DateOfBirth = new DateTime(1990, 1, 2) });
        booking.Travellers.Add(new Traveller { FirstName = "Second", LastName = "Passenger", DateOfBirth = new DateTime(1991, 3, 4) });
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking.Id;
    }

    private static async Task<string> Html(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static async Task<string> Token(HttpClient client, string path)
    {
        var match = Regex.Match(await Html(client, path), "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success);
        return match.Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> Confirm(HttpClient client, int id)
        => await client.PostAsync($"/Admin/Bookings/Details/{id}?handler=Confirm", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = await Token(client, $"/Admin/Bookings/Details/{id}")
        }));

    private static async Task<BookingStatus> StoredStatus(WebApplicationFactory<Program> factory, int id)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Bookings.Where(b => b.Id == id).Select(b => b.Status).SingleAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Anonymous_and_Client_users_cannot_read_or_confirm_admin_bookings(bool signedIn)
    {
        using var factory = new RegistrationFactory();
        using var client = signedIn ? await SignIn(factory, admin: false) : Client(factory);
        var id = await Seed(factory, email: signedIn ? "client@example.com" : "alice@example.com");
        foreach (var path in new[] { "/Admin/Bookings", $"/Admin/Bookings/Details/{id}" })
            Assert.Contains((await client.GetAsync(path)).StatusCode, new[] { HttpStatusCode.Redirect, HttpStatusCode.Forbidden });
        var response = await client.PostAsync($"/Admin/Bookings/Details/{id}?handler=Confirm",
            new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Redirect, HttpStatusCode.Forbidden });
        Assert.Equal(BookingStatus.Pending, await StoredStatus(factory, id));
    }

    [Fact]
    public async Task Admin_can_see_all_customers_and_complete_booking_details()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        await Seed(factory, BookingStatus.Cancelled, "ADMIN-BK-2", "bob@example.com");
        var list = await Html(client, "/Admin/Bookings");
        foreach (var value in new[] { "ADMIN-BK-1", "ADMIN-BK-2", "alice@example.com", "bob@example.com", "Alice Customer", "Riga Weekend", "Riga", "Pending", "Cancelled" })
            Assert.Contains(value, list);
        Assert.Contains((250m).ToString("0.00"), list);
        Assert.Contains($"href=\"/Admin/Bookings/Details/{id}\"", list);
        var detail = await Html(client, $"/Admin/Bookings/Details/{id}");
        foreach (var value in new[] { "ADMIN-BK-1", "alice@example.com", "Alice Customer", "+37120000000", "First Passenger", "Second Passenger", "02.01.1990", "04.03.1991", "Passengers: 2", "Confirm Booking" })
            Assert.Contains(value, detail);
        Assert.Contains(DateTime.UtcNow.Date.AddDays(10).ToString("dd.MM.yyyy"), detail);
        using var scope = factory.Services.CreateScope();
        var hash = (await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.SingleAsync(u => u.Email == "admin@example.com")).PasswordHash!;
        Assert.DoesNotContain(hash, list);
        Assert.DoesNotContain(hash, detail);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Admin/Bookings/Details/999999")).StatusCode);
    }

    [Theory]
    [InlineData("Search=%20bk-1%20", true, false)]
    [InlineData("Search=ALICE%40EXAMPLE", true, false)]
    [InlineData("Status=Cancelled", false, true)]
    [InlineData("Search=example.com&Status=Pending", true, false)]
    public async Task Search_and_status_filters_can_be_combined(string query, bool first, bool second)
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        await Seed(factory);
        await Seed(factory, BookingStatus.Cancelled, "ADMIN-BK-2", "bob@example.com");
        var html = await Html(client, "/Admin/Bookings?" + query);
        Assert.Equal(first, html.Contains("ADMIN-BK-1"));
        Assert.Equal(second, html.Contains("ADMIN-BK-2"));
        Assert.Contains("method=\"get\"", html);
        Assert.Contains("href=\"/Admin/Bookings\"", html);
    }

    [Theory]
    [InlineData("Status=99")]
    [InlineData("Status=invalid")]
    public async Task Invalid_filter_status_shows_validation(string query)
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        await Seed(factory);
        var html = await Html(client, "/Admin/Bookings?" + query);
        Assert.Contains("validation-summary-errors", html);
        Assert.DoesNotContain("ADMIN-BK-1", html);
    }

    [Fact]
    public async Task Pending_confirmation_succeeds_without_changing_other_booking_data()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var response = await Confirm(client, id);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var html = await Html(client, response.Headers.Location!.OriginalString);
        Assert.Contains("Booking successfully confirmed", html);
        Assert.Contains("Confirmed", html);
        Assert.DoesNotContain("Confirm Booking</button>", html);
        Assert.Equal(BookingStatus.Confirmed, await StoredStatus(factory, id));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var booking = await db.Bookings.Include(b => b.Travellers).SingleAsync();
        Assert.Equal("ADMIN-BK-1", booking.BookingNumber);
        Assert.Equal(2, booking.PersonCount);
        Assert.Equal(250m, booking.TotalPrice);
        Assert.Equal(2, booking.Travellers.Count);
        Assert.Equal(10, (await db.Travels.SingleAsync()).Capacity);
    }

    [Theory]
    [InlineData(BookingStatus.Confirmed)]
    [InlineData(BookingStatus.Cancelled)]
    [InlineData(BookingStatus.Completed)]
    public async Task Ineligible_statuses_hide_confirmation_and_reject_tampered_post(BookingStatus status)
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory, status);
        Assert.DoesNotContain("Confirm Booking</button>", await Html(client, $"/Admin/Bookings/Details/{id}"));
        var response = await Confirm(client, id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Only pending bookings can be confirmed", await response.Content.ReadAsStringAsync());
        Assert.Equal(status, await StoredStatus(factory, id));
    }

    [Fact]
    public async Task Confirmation_rechecks_status_after_admin_loaded_page()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var token = await Token(client, $"/Admin/Bookings/Details/{id}");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.Bookings.SingleAsync()).Status = BookingStatus.Cancelled;
            await db.SaveChangesAsync();
        }
        var response = await client.PostAsync($"/Admin/Bookings/Details/{id}?handler=Confirm",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Only pending bookings", await response.Content.ReadAsStringAsync());
        Assert.Equal(BookingStatus.Cancelled, await StoredStatus(factory, id));
    }

    [Fact]
    public async Task Inactive_travel_cannot_be_confirmed()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory, active: false);
        Assert.DoesNotContain("Confirm Booking</button>", await Html(client, $"/Admin/Bookings/Details/{id}"));
        var response = await Confirm(client, id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Bookings for inactive travel cannot be confirmed", await response.Content.ReadAsStringAsync());
        Assert.Equal(BookingStatus.Pending, await StoredStatus(factory, id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid-token")]
    public async Task Confirmation_requires_valid_csrf(string? token)
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        await Html(client, $"/Admin/Bookings/Details/{id}");
        var fields = new Dictionary<string, string>();
        if (token is not null) fields["__RequestVerificationToken"] = token;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/Admin/Bookings/Details/{id}?handler=Confirm",
            new FormUrlEncodedContent(fields))).StatusCode);
        Assert.Equal(BookingStatus.Pending, await StoredStatus(factory, id));
    }

    [Fact]
    public async Task Empty_states_navigation_and_customer_links_are_preserved()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        Assert.Contains("There are no customer bookings yet", await Html(client, "/Admin/Bookings"));
        await Seed(factory);
        Assert.Contains("No bookings match your filters", await Html(client, "/Admin/Bookings?Search=missing"));
        Assert.Contains("href=\"/Admin/Bookings\"", await Html(client, "/Admin"));
        var home = await Html(client, "/");
        Assert.DoesNotContain("Admin Bookings</a>", home);
        Assert.Contains("Admin Dashboard</a>", home);
        Assert.Contains("href=\"/Bookings\"", home);
        Assert.Contains("href=\"/Profile\"", home);
        using var customer = await SignIn(factory, admin: false);
        Assert.DoesNotContain("Admin Bookings</a>", await Html(customer, "/"));
    }

    [Fact]
    public async Task Confirmation_failure_preserves_pending_status_and_shows_safe_error()
    {
        using var original = new RegistrationFactory();
        using var factory = original.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddDbContext<ApplicationDbContext>(options => options.AddInterceptors(new FailConfirmation()))));
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var response = await Confirm(client, id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Confirmation could not be saved", html);
        Assert.DoesNotContain("private confirmation error", html);
        Assert.Equal(BookingStatus.Pending, await StoredStatus(factory, id));
    }

    private sealed class FailConfirmation : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<Booking>().Any(e => e.State == EntityState.Modified
                && e.Entity.Status == BookingStatus.Confirmed)) throw new DbUpdateException("private confirmation error");
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
