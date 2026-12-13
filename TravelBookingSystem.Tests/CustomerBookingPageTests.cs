using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using Xunit;

namespace TravelBookingSystem.Tests;

public sealed class CustomerBookingPageTests
{
    private static HttpClient Client(WebApplicationFactory<Program> factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static async Task<HttpClient> SignIn(WebApplicationFactory<Program> factory, string email = "customer@example.com")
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

    private static async Task<int> Seed(WebApplicationFactory<Program> factory, bool reservations = false)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var travel = new Travel
        {
            Title = "Riga Weekend", Destination = "Riga", TravelType = "City", Description = "Old town",
            StartDate = DateTime.UtcNow.Date.AddDays(10), EndDate = DateTime.UtcNow.Date.AddDays(12),
            PricePerPerson = 125.50m, Capacity = 5
        };
        db.Travels.Add(travel);
        if (reservations)
        {
            var user = await db.Users.FirstAsync();
            foreach (var status in new[] { BookingStatus.Pending, BookingStatus.Confirmed, BookingStatus.Cancelled })
                db.Bookings.Add(new Booking { BookingNumber = "EXISTING-" + status, UserId = user.Id,
                    Travel = travel, PersonCount = 1, TotalPrice = 125.50m, Status = status });
        }
        await db.SaveChangesAsync();
        return travel.Id;
    }

    private static async Task<string> Token(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success);
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static Dictionary<string, string> Fields(int id, int count = 2)
    {
        var fields = new Dictionary<string, string> { ["Id"] = id.ToString(), ["PersonCount"] = count.ToString() };
        for (var i = 0; i < count; i++)
        {
            fields[$"Travellers[{i}].FirstName"] = "Test";
            fields[$"Travellers[{i}].LastName"] = "Passenger" + i;
            fields[$"Travellers[{i}].DateOfBirth"] = "1990-01-02";
        }
        return fields;
    }

    private static async Task<HttpResponseMessage> Submit(HttpClient client, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = await Token(client, $"/Travels/Book?id={fields["Id"]}&personCount=2");
        return await client.PostAsync("/Travels/Book", new FormUrlEncodedContent(fields));
    }

    [Fact]
    public async Task Anonymous_customer_returns_to_selected_booking_after_login_and_external_return_is_ignored()
    {
        using var factory = new RegistrationFactory();
        using var registered = await SignIn(factory);
        var id = await Seed(factory);
        using var client = Client(factory);
        var denied = await client.GetAsync($"/Travels/Book?id={id}&personCount=2");
        Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
        Assert.StartsWith("/Login", denied.Headers.Location!.OriginalString);
        var loginUrl = denied.Headers.Location.OriginalString;
        var fields = new Dictionary<string, string>
        {
            ["Input.Email"] = "customer@example.com", ["Input.Password"] = "StrongPass1!",
            ["ReturnUrl"] = $"/Travels/Book?id={id}&personCount=2",
            ["__RequestVerificationToken"] = await Token(client, loginUrl)
        };
        var login = await client.PostAsync(loginUrl, new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal(fields["ReturnUrl"], login.Headers.Location!.OriginalString);
        fields["ReturnUrl"] = "https://evil.example/";
        fields["__RequestVerificationToken"] = await Token(client, "/Login");
        var external = await client.PostAsync("/Login", new FormUrlEncodedContent(fields));
        Assert.Equal("/Profile", external.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Page_shows_travel_active_reservations_matching_forms_and_server_total()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory, reservations: true);
        var response = await client.GetAsync($"/Travels/Book?id={id}&personCount=3");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("Riga Weekend", html);
        Assert.Contains("Riga", html);
        Assert.Contains(DateTime.UtcNow.Date.AddDays(10).ToString("dd.MM.yyyy"), html);
        Assert.Contains("<strong>3</strong>", html);
        Assert.Contains((376.50m).ToString("0.00"), html);
        Assert.Equal(3, Regex.Matches(html, "<fieldset").Count);
        var details = await (await client.GetAsync($"/Travels/Details?id={id}")).Content.ReadAsStringAsync();
        Assert.Contains($"/Travels/Book?id={id}", details);
    }

    [Fact]
    public async Task Submission_saves_complete_booking_and_owner_only_confirmation()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var fields = Fields(id);
        fields["TotalPrice"] = "0.01";
        fields["UserId"] = "someone-else";
        var response = await Submit(client, fields);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        var confirmation = await client.GetAsync(location);
        Assert.Equal(HttpStatusCode.OK, confirmation.StatusCode);
        var html = WebUtility.HtmlDecode(await confirmation.Content.ReadAsStringAsync());
        Assert.Contains("Pending", html);
        Assert.Contains("Passenger0", html);
        Assert.Contains("Passenger1", html);
        Assert.Contains((251m).ToString("0.00"), html);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var booking = await db.Bookings.Include(b => b.Travellers).SingleAsync();
        Assert.StartsWith("BK-", booking.BookingNumber);
        Assert.Equal(2, booking.PersonCount);
        Assert.Equal(251m, booking.TotalPrice);
        Assert.Equal(2, booking.Travellers.Count);
        Assert.Equal((await db.Users.SingleAsync()).Id, booking.UserId);
        Assert.Contains(booking.BookingNumber, html);
        using var other = await SignIn(factory, "other@example.com");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(location)).StatusCode);
        using var anonymous = Client(factory);
        Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync(location)).StatusCode);
    }

    [Theory]
    [InlineData("Travellers[0].FirstName", "")]
    [InlineData("Travellers[0].LastName", "   ")]
    [InlineData("Travellers[0].DateOfBirth", "")]
    [InlineData("Travellers[0].DateOfBirth", "2999-01-01")]
    [InlineData("Travellers[0].DateOfBirth", "0001-01-01")]
    [InlineData("Travellers[0].DateOfBirth", "not-a-date")]
    [InlineData("PersonCount", "0")]
    [InlineData("PersonCount", "101")]
    [InlineData("PersonCount", "not-a-number")]
    public async Task Invalid_input_has_no_partial_reservation(string field, string value)
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var fields = Fields(id);
        fields[field] = value;
        var response = await Submit(client, fields);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("validation-summary-errors", await response.Content.ReadAsStringAsync());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(await db.Bookings.ToListAsync());
        Assert.Empty(await db.Travellers.ToListAsync());
    }

    [Fact]
    public async Task Missing_travellers_are_rejected_and_forms_can_be_redisplayed()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var fields = Fields(id, 1);
        fields["PersonCount"] = "2";
        var response = await Submit(client, fields);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("every passenger", await response.Content.ReadAsStringAsync());
        using var scope = factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Bookings.AnyAsync());
    }

    [Fact]
    public async Task Availability_is_rechecked_after_page_load_and_overbooking_is_rejected()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var fields = Fields(id, 2);
        fields["__RequestVerificationToken"] = await Token(client, $"/Travels/Book?id={id}");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync();
            db.Bookings.Add(new Booking { BookingNumber = "LAST-SEATS", TravelId = id,
                UserId = user.Id, PersonCount = 4, TotalPrice = 502m });
            await db.SaveChangesAsync();
        }
        var response = await client.PostAsync("/Travels/Book", new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Not enough available places", await response.Content.ReadAsStringAsync());
        using var check = factory.Services.CreateScope();
        Assert.Single(await check.ServiceProvider.GetRequiredService<ApplicationDbContext>().Bookings.ToListAsync());
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("past")]
    [InlineData("missing")]
    public async Task Unavailable_travel_cannot_be_opened_or_booked(string state)
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var fields = Fields(id);
        fields["__RequestVerificationToken"] = await Token(client, $"/Travels/Book?id={id}");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var travel = await db.Travels.SingleAsync();
            if (state == "missing") db.Travels.Remove(travel);
            if (state == "inactive") travel.IsActive = false;
            if (state == "past") travel.StartDate = DateTime.UtcNow.Date.AddDays(-1);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Travels/Book?id={id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsync("/Travels/Book", new FormUrlEncodedContent(fields))).StatusCode);
        using var check = factory.Services.CreateScope();
        Assert.False(await check.ServiceProvider.GetRequiredService<ApplicationDbContext>().Bookings.AnyAsync());
    }

    [Fact]
    public async Task Missing_antiforgery_token_prevents_booking()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var response = await client.PostAsync("/Travels/Book", new FormUrlEncodedContent(Fields(id)));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Bookings.AnyAsync());
    }

    [Fact]
    public async Task Traveller_database_failure_rolls_back_booking_and_shows_safe_error()
    {
        using var original = new RegistrationFactory();
        using var factory = original.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddDbContext<ApplicationDbContext>(options => options.AddInterceptors(new FailTravellerInsert()))));
        using var client = await SignIn(factory);
        var id = await Seed(factory);
        var response = await Submit(client, Fields(id));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Booking could not be saved", html);
        Assert.DoesNotContain("private persistence detail", html);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(await db.Bookings.ToListAsync());
        Assert.Empty(await db.Travellers.ToListAsync());
    }

    private sealed class FailTravellerInsert : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("INSERT INTO \"Travellers\""))
                throw new DbUpdateException("private persistence detail");
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
