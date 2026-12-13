using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using TravelBookingSystem.Services;
using Xunit;

namespace TravelBookingSystem.Tests;

public sealed class TravelCatalogPageTests
{
    private static readonly DateTime Today = DateTime.UtcNow.Date;
    private static HttpClient Client(RegistrationFactory factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static async Task<Dictionary<string, int>> Seed(RegistrationFactory factory)
    {
        _ = factory.Server;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Travel Trip(string title, string destination, string type, decimal price, int days, bool active = true) => new()
        {
            Title = title, Destination = destination, TravelType = type, PricePerPerson = price, Capacity = 6,
            StartDate = Today.AddDays(days), EndDate = Today.AddDays(days + 2), IsActive = active,
            ImageUrl = "https://example.com/image.jpg", Description = "Travel description"
        };
        var trips = new[]
        {
            Trip("Paris Getaway", "Paris", "City Break", 250.50m, 10),
            Trip("Parham Holiday", "Parham", "Beach Holiday", 700m, 20),
            Trip("Rome Classic", "Rome", "City Break", 100m, 30),
            Trip("Alps Hiking", "Alps", "Adventure", 400m, 40),
            Trip("Hidden Offer", "Paris", "City Break", 50m, 15, false),
            Trip("Expired Offer", "Paris", "City Break", 10m, -1)
        };
        db.Travels.AddRange(trips);
        await db.SaveChangesAsync();
        return trips.ToDictionary(t => t.Title, t => t.Id);
    }

    private static async Task<string> Html(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("Par")]
    [InlineData("pAr")]
    [InlineData("  PAR  ")]
    public async Task Destination_is_partial_case_insensitive_and_trimmed(string destination)
    {
        using var factory = new RegistrationFactory();
        using var client = Client(factory);
        await Seed(factory);
        var html = await Html(client, "/Travels?Filter.Destination=" + Uri.EscapeDataString(destination));
        Assert.Contains("Paris Getaway", html);
        Assert.Contains("Parham Holiday", html);
        Assert.DoesNotContain("Rome Classic", html);
        Assert.DoesNotContain("Hidden Offer", html);
        Assert.DoesNotContain("Expired Offer", html);
    }

    [Theory]
    [InlineData("Filter.TravelType=City%20Break", "Paris Getaway", "Parham Holiday")]
    [InlineData("Filter.MinPrice=500", "Parham Holiday", "Rome Classic")]
    [InlineData("Filter.MaxPrice=250.50", "Paris Getaway", "Parham Holiday")]
    [InlineData("Filter.MinPrice=250.50&Filter.MaxPrice=250.50", "Paris Getaway", "Rome Classic")]
    public async Task Type_and_price_filters_work_independently_and_inclusively(string query, string included, string excluded)
    {
        using var factory = new RegistrationFactory();
        using var client = Client(factory);
        await Seed(factory);
        var html = await Html(client, "/Travels?" + query);
        Assert.Contains(included, html);
        Assert.DoesNotContain(excluded, html);
    }

    [Fact]
    public async Task Optional_dates_and_combined_filters_work_and_preserve_values()
    {
        using var factory = new RegistrationFactory();
        using var client = Client(factory);
        await Seed(factory);
        var from = Today.AddDays(10).ToString("yyyy-MM-dd");
        var to = Today.AddDays(20).ToString("yyyy-MM-dd");
        var earliest = await Html(client, $"/Travels?Filter.StartFrom={to}");
        Assert.DoesNotContain("Paris Getaway", earliest);
        Assert.Contains("Parham Holiday", earliest);
        var latest = await Html(client, $"/Travels?Filter.StartTo={from}");
        Assert.Contains("Paris Getaway", latest);
        Assert.DoesNotContain("Parham Holiday", latest);
        var combined = await Html(client, $"/Travels?Filter.Destination=Par&Filter.TravelType=City%20Break&Filter.MinPrice=0&Filter.MaxPrice=500&Filter.StartFrom={from}&Filter.StartTo={to}");
        Assert.Contains("Paris Getaway", combined);
        Assert.DoesNotContain("Parham Holiday", combined);
        Assert.DoesNotContain("Rome Classic", combined);
        Assert.Contains("value=\"Par\"", combined);
        Assert.Matches("<option[^>]*selected=\"selected\"[^>]*value=\"City Break\"|<option[^>]*value=\"City Break\"[^>]*selected=\"selected\"", combined);
        Assert.Contains($"value=\"{from}\"", combined);
        Assert.Contains($"value=\"{to}\"", combined);
        Assert.Contains("method=\"get\"", combined);
        Assert.Contains("href=\"/Travels\"", combined);
        var reset = await Html(client, "/Travels");
        Assert.Contains("Rome Classic", reset);
        Assert.DoesNotContain("0001-01-01", reset);
        Assert.Contains("All Types", reset);
    }

    [Theory]
    [InlineData("Filter.MinPrice=-1")]
    [InlineData("Filter.MaxPrice=-1")]
    [InlineData("Filter.MinPrice=500&Filter.MaxPrice=100")]
    [InlineData("Filter.MinPrice=abc")]
    [InlineData("Filter.MaxPrice=100000000")]
    [InlineData("Filter.MaxPrice=10.555")]
    [InlineData("Filter.StartFrom=not-a-date")]
    [InlineData("Filter.StartFrom=2027-12-31&Filter.StartTo=2027-01-01")]
    public async Task Invalid_filter_values_show_validation_instead_of_results(string query)
    {
        using var factory = new RegistrationFactory();
        using var client = Client(factory);
        await Seed(factory);
        var html = await Html(client, "/Travels?" + query);
        Assert.Contains("validation-summary-errors", html);
        Assert.DoesNotContain("Paris Getaway", html);
        Assert.DoesNotContain("No travels match", html);
    }

    [Theory]
    [InlineData("lv-LV")]
    [InlineData("en-US")]
    public async Task Decimal_query_and_number_inputs_are_invariant_in_both_cultures(string culture)
    {
        using var cultureScope = new TestCultureScope(culture);
        using var factory = new RegistrationFactory();
        using var client = Client(factory);
        await Seed(factory);
        var html = await Html(client, "/Travels?Filter.MinPrice=250.50&Filter.MaxPrice=250.50");
        Assert.Contains("Paris Getaway", html);
        Assert.DoesNotContain("Rome Classic", html);
        Assert.DoesNotContain("validation-summary-errors", html);
        Assert.Matches("name=\"Filter.MinPrice\"[^>]*value=\"250.50\"", html);
        Assert.Matches("name=\"Filter.MaxPrice\"[^>]*value=\"250.50\"", html);
        Assert.Contains("validation-summary-errors", await Html(client, "/Travels?Filter.MinPrice=1.234"));
    }

    [Fact]
    public async Task Empty_states_distinguish_no_offers_from_no_filter_matches()
    {
        using var factory = new RegistrationFactory();
        using var client = Client(factory);
        var empty = await Html(client, "/Travels");
        Assert.Contains("no active upcoming travel offers", empty);
        Assert.DoesNotContain("No travels match", empty);
        await Seed(factory);
        var filtered = await Html(client, "/Travels?Filter.Destination=Unknown");
        Assert.Contains("No travels match your filters", filtered);
        Assert.Contains("Clear Filters", filtered);
        Assert.DoesNotContain("no active upcoming travel offers", filtered);
    }

    [Fact]
    public async Task Past_and_inactive_offers_are_hidden_in_catalog_and_direct_details()
    {
        using var factory = new RegistrationFactory();
        using var client = Client(factory);
        var ids = await Seed(factory);
        var html = await Html(client, "/Travels");
        foreach (var title in new[] { "Hidden Offer", "Expired Offer" })
        {
            Assert.DoesNotContain(title, html);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Travels/Details?id={ids[title]}")).StatusCode);
        }
    }

    [Theory]
    [InlineData(BookingStatus.Pending, 4)]
    [InlineData(BookingStatus.Confirmed, 4)]
    [InlineData(BookingStatus.Cancelled, 6)]
    [InlineData(BookingStatus.Completed, 6)]
    public async Task Catalog_and_details_use_reserved_person_count_not_traveller_count(BookingStatus status, int available)
    {
        using var factory = new RegistrationFactory();
        using var client = Client(factory);
        var ids = await Seed(factory);
        var id = ids["Paris Getaway"];
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = new ApplicationUser { UserName = "fixture@example.com", Email = "fixture@example.com" };
            db.Users.Add(user);
            db.Bookings.Add(new Booking { BookingNumber = "CATALOG", User = user, TravelId = id,
                PersonCount = 2, TotalPrice = 501m, Status = status });
            await db.SaveChangesAsync();
        }
        var catalog = await Html(client, "/Travels?Filter.Destination=Paris");
        Assert.Contains($"Available places: {available}", catalog);
        var detail = await Html(client, $"/Travels/Details?id={id}");
        Assert.Matches($"Available Places:</strong>\\s*{available}", detail);
        Assert.Contains($"/Travels/Book?id={id}", detail);
        Assert.Contains("https://example.com/image.jpg", catalog);
    }

    [Fact]
    public async Task Fully_booked_offer_hides_booking_action_and_cancellation_reopens_it()
    {
        using var factory = new RegistrationFactory();
        using var client = Client(factory);
        var ids = await Seed(factory);
        var id = ids["Paris Getaway"];
        string userId;
        int bookingId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = new ApplicationUser { UserName = "fixture@example.com", Email = "fixture@example.com" };
            db.Users.Add(user);
            var booking = new Booking { BookingNumber = "FULL", User = user, TravelId = id, PersonCount = 6, TotalPrice = 1503m };
            db.Bookings.Add(booking);
            await db.SaveChangesAsync();
            userId = user.Id;
            bookingId = booking.Id;
        }
        Assert.Contains("Fully Booked", await Html(client, "/Travels?Filter.Destination=Paris"));
        var detail = await Html(client, $"/Travels/Details?id={id}");
        Assert.Contains("Fully Booked", detail);
        Assert.DoesNotContain("Book This Travel", detail);
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<BookingService>().CancelBookingAsync(userId, bookingId);
        Assert.DoesNotContain("Fully Booked", await Html(client, "/Travels?Filter.Destination=Paris"));
        var reopened = await Html(client, $"/Travels/Details?id={id}");
        Assert.Matches("Available Places:</strong>\\s*6", reopened);
        Assert.Contains("Book This Travel", reopened);
    }
}
