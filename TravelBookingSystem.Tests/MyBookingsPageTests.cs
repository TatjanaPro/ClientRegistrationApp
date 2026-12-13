using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using TravelBookingSystem.Services;
using Xunit;

namespace TravelBookingSystem.Tests;

public sealed class MyBookingsPageTests
{
    private static HttpClient Client(WebApplicationFactory<Program> factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static async Task<HttpClient> SignIn(WebApplicationFactory<Program> factory, string email = "owner@example.com")
    {
        var client = Client(factory);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Customer", lastName = "Test", email,
            password = "StrongPass1!", confirmPassword = "StrongPass1!"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login?useSessionCookies=true",
            new { email, password = "StrongPass1!" })).StatusCode);
        return client;
    }

    private static async Task<int> Seed(WebApplicationFactory<Program> factory,
        BookingStatus status = BookingStatus.Pending, string email = "owner@example.com", string reference = "MY-BOOKING")
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        var travel = new Travel
        {
            Title = "Riga Weekend", Destination = "Riga", TravelType = "City", Capacity = 5,
            StartDate = DateTime.UtcNow.Date.AddDays(10), EndDate = DateTime.UtcNow.Date.AddDays(12), PricePerPerson = 100m
        };
        var booking = new Booking { BookingNumber = reference, Travel = travel, UserId = user.Id,
            PersonCount = 2, TotalPrice = 200m, Status = status };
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

    private static async Task<HttpResponseMessage> Cancel(HttpClient client, int id, bool confirmed = true)
        => await client.PostAsync($"/Bookings/Details/{id}?handler=Cancel", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["ConfirmCancellation"] = confirmed.ToString(),
            ["__RequestVerificationToken"] = await Token(client, $"/Bookings/Details/{id}")
        }));

    private static async Task<BookingStatus> StoredStatus(WebApplicationFactory<Program> factory, int id)
    {
        using var scope = factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Bookings.AsNoTracking().SingleAsync(b => b.Id == id)).Status;
    }

    [Fact]
    public async Task Anonymous_requests_cannot_read_or_cancel_bookings()
    {
        using var factory = new RegistrationFactory();
        using var owner = await SignIn(factory);
        var id = await Seed(factory);
        using var anonymous = Client(factory);
        Assert.Equal(HttpStatusCode.Redirect, (await anonymous.GetAsync("/Bookings")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await anonymous.GetAsync($"/Bookings/Details/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await anonymous.PostAsync($"/Bookings/Details/{id}?handler=Cancel",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["ConfirmCancellation"] = "true" }))).StatusCode);
        Assert.Equal(BookingStatus.Pending, await StoredStatus(factory, id));
    }

    [Fact]
    public async Task Empty_list_has_friendly_message_and_catalog_navigation()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var html = await Html(client, "/Bookings");
        Assert.Contains("You don't have any bookings yet", html);
        Assert.Contains("href=\"/Travels\"", html);
    }

    [Fact]
    public async Task List_and_details_show_only_owners_booking_and_travellers()
    {
        using var factory = new RegistrationFactory();
        using var owner = await SignIn(factory);
        var id = await Seed(factory);
        using var other = await SignIn(factory, "other@example.com");
        await Seed(factory, email: "other@example.com", reference: "OTHER-PRIVATE");
        var html = await Html(owner, "/Bookings");
        Assert.Contains("Riga Weekend", html);
        Assert.Contains("Riga", html);
        Assert.Contains("MY-BOOKING", html);
        Assert.DoesNotContain("OTHER-PRIVATE", html);
        Assert.Contains("Pending", html);
        Assert.Contains("Passengers: 2", html);
        Assert.Contains((200m).ToString("0.00"), html);
        Assert.Contains(DateTime.UtcNow.Date.AddDays(10).ToString("dd.MM.yyyy"), html);
        Assert.Contains(DateTime.UtcNow.Date.AddDays(12).ToString("dd.MM.yyyy"), html);
        Assert.Contains(DateTime.UtcNow.ToLocalTime().ToString("dd.MM.yyyy"), html);
        Assert.Contains($"href=\"/Bookings/Details/{id}\"", html);
        var detail = await Html(owner, $"/Bookings/Details/{id}");
        Assert.Contains("First Passenger", detail);
        Assert.Contains("Second Passenger", detail);
        Assert.Contains("02.01.1990", detail);
        Assert.Contains("04.03.1991", detail);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/Bookings/Details/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/Bookings/Details/999999")).StatusCode);
        var otherToken = await Token(other, "/Profile");
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/Bookings/Details/{id}?handler=Cancel",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["ConfirmCancellation"] = "true", ["__RequestVerificationToken"] = otherToken }))).StatusCode);
        Assert.Equal(BookingStatus.Pending, await StoredStatus(factory, id));
    }

    [Theory]
    [InlineData(BookingStatus.Pending)]
    [InlineData(BookingStatus.Confirmed)]
    public async Task Cancellation_releases_places_and_preserves_booking_travellers_and_capacity(BookingStatus status)
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory, status);
        int travelId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            travelId = (await db.Bookings.SingleAsync()).TravelId;
            var availability = await scope.ServiceProvider.GetRequiredService<BookingService>().CheckAvailabilityAsync(travelId, 1);
            Assert.Equal(3, JsonSerializer.SerializeToElement(availability).GetProperty("AvailableSeats").GetInt32());
        }
        Assert.Contains("Cancel Booking", await Html(client, $"/Bookings/Details/{id}"));
        var response = await Cancel(client, id);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var html = await Html(client, response.Headers.Location!.OriginalString);
        Assert.Contains("Booking successfully cancelled", html);
        Assert.DoesNotContain("Cancel Booking</button>", html);
        Assert.Contains("Cancelled", html);
        Assert.Equal(BookingStatus.Cancelled, await StoredStatus(factory, id));
        using var check = factory.Services.CreateScope();
        var context = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(5, (await context.Travels.SingleAsync()).Capacity);
        Assert.Equal(2, await context.Travellers.CountAsync());
        Assert.Single(await context.Bookings.ToListAsync());
        var after = await check.ServiceProvider.GetRequiredService<BookingService>().CheckAvailabilityAsync(travelId, 1);
        Assert.Equal(5, JsonSerializer.SerializeToElement(after).GetProperty("AvailableSeats").GetInt32());
        Assert.Contains("Cancelled", await Html(client, "/Bookings"));
        // A replay cannot release places twice.
        var repeat = await client.PostAsync($"/Bookings/Details/{id}?handler=Cancel", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["ConfirmCancellation"] = "true", ["__RequestVerificationToken"] = await Token(client, "/Profile")
        }));
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Contains("already cancelled", await repeat.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(BookingStatus.Cancelled)]
    [InlineData(BookingStatus.Completed)]
    public async Task Ineligible_booking_has_no_cancel_button_and_rejects_tampered_post(BookingStatus status)
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory, status);
        Assert.DoesNotContain("Cancel Booking</button>", await Html(client, $"/Bookings/Details/{id}"));
        var token = await Token(client, "/Profile");
        var response = await client.PostAsync($"/Bookings/Details/{id}?handler=Cancel", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["ConfirmCancellation"] = "true", ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(status == BookingStatus.Completed ? "Completed bookings cannot be cancelled" : "Booking is already cancelled",
            await response.Content.ReadAsStringAsync());
        Assert.Equal(status, await StoredStatus(factory, id));
    }

    [Fact]
    public async Task Cancellation_requires_explicit_confirmation()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var response = await Cancel(client, id, confirmed: false);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Please confirm", await response.Content.ReadAsStringAsync());
        Assert.Equal(BookingStatus.Pending, await StoredStatus(factory, id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid-token")]
    public async Task Missing_or_invalid_csrf_prevents_cancellation(string? token)
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        await Html(client, $"/Bookings/Details/{id}");
        var fields = new Dictionary<string, string> { ["ConfirmCancellation"] = "true" };
        if (token is not null) fields["__RequestVerificationToken"] = token;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/Bookings/Details/{id}?handler=Cancel",
            new FormUrlEncodedContent(fields))).StatusCode);
        Assert.Equal(BookingStatus.Pending, await StoredStatus(factory, id));
    }

    [Fact]
    public async Task Navigation_profile_and_confirmation_link_to_dedicated_bookings_page()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var home = await Html(client, "/");
        Assert.Contains("href=\"/Bookings\"", home);
        Assert.DoesNotContain("Admin Dashboard</a>", home);
        var profile = await Html(client, "/Profile");
        Assert.Contains("Personal Information", profile);
        Assert.Contains("owner@example.com", profile);
        Assert.Contains("View My Bookings", profile);
        Assert.DoesNotContain("MY-BOOKING", profile);
        var confirmation = await Html(client, $"/Bookings/Confirmation/{id}");
        Assert.Contains("href=\"/Bookings\"", confirmation);
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>();
            Assert.True((await users.AddToRoleAsync((await users.FindByEmailAsync("owner@example.com"))!, "Admin")).Succeeded);
        }
        await client.PostAsJsonAsync("/api/auth/login?useSessionCookies=true", new { email = "owner@example.com", password = "StrongPass1!" });
        Assert.Contains("Admin Dashboard</a>", await Html(client, "/"));
        using var anonymous = Client(factory);
        Assert.DoesNotContain("href=\"/Bookings\"", await Html(anonymous, "/"));
    }

    [Fact]
    public async Task Cancellation_save_failure_preserves_status_and_shows_safe_error()
    {
        using var original = new RegistrationFactory();
        using var factory = original.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddDbContext<ApplicationDbContext>(options => options.AddInterceptors(new FailCancellation()))));
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var response = await Cancel(client, id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Cancellation could not be saved", html);
        Assert.DoesNotContain("private cancellation error", html);
        Assert.Equal(BookingStatus.Pending, await StoredStatus(factory, id));
    }

    [Fact]
    public async Task Existing_cancellation_API_preserves_status_responses()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/api/bookings/{id}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync($"/api/bookings/{id}/cancel", null)).StatusCode);
    }

    private sealed class FailCancellation : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<Booking>().Any(entry => entry.State == EntityState.Modified
                && entry.Entity.Status == BookingStatus.Cancelled))
                throw new DbUpdateException("private cancellation error");
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
