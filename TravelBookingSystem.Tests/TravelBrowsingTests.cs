using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using Xunit;

namespace TravelBookingSystem.Tests;

public sealed class TravelBrowsingTests
{
    private static readonly DateTime Today = DateTime.UtcNow.Date;

    private static HttpClient CreateClient(RegistrationFactory factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static Travel NewTravel(string title, string destination, string type, int startInDays,
        decimal price, bool active = true) => new()
    {
        Title = title,
        Destination = destination,
        Description = $"{title} description",
        TravelType = type,
        StartDate = Today.AddDays(startInDays),
        EndDate = Today.AddDays(startInDays + 7),
        PricePerPerson = price,
        Capacity = 20,
        ImageUrl = "https://example.com/img.jpg",
        IsActive = active
    };

    private static async Task<Dictionary<string, int>> Seed(RegistrationFactory factory)
    {
        // Ensure the host (and its SQLite schema) is built before seeding.
        _ = factory.Server;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var travels = new[]
        {
            NewTravel("Paris Getaway", "Paris", "City", 30, 500m),
            NewTravel("Alps Hiking", "Alps", "Adventure", 10, 900m),
            NewTravel("Rome Classic", "Rome", "City", 60, 700m),
            NewTravel("Hidden Trip", "Paris", "City", 20, 400m, active: false),
            NewTravel("Past Trip", "Paris", "City", -5, 300m),
        };
        db.Travels.AddRange(travels);
        await db.SaveChangesAsync();
        return travels.ToDictionary(t => t.Title, t => t.Id);
    }

    private static string[] Titles(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("title").GetString()!).ToArray();

    [Fact]
    public async Task Anonymous_users_see_only_active_upcoming_travels_ordered_by_start_date()
    {
        using var factory = new RegistrationFactory();
        await Seed(factory);
        using var client = CreateClient(factory);

        var response = await client.GetAsync("/api/travels");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(new[] { "Alps Hiking", "Paris Getaway", "Rome Classic" }, Titles(page));
        Assert.Equal(3, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(20, page.GetProperty("pageSize").GetInt32());
        Assert.Equal(1, page.GetProperty("totalPages").GetInt32());

        var first = page.GetProperty("items")[0];
        Assert.Equal(
            new[] { "capacity", "description", "destination", "endDate", "id", "imageUrl",
                "pricePerPerson", "startDate", "title", "travelType" },
            first.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray());
    }

    [Theory]
    [InlineData("?destination=Paris", new[] { "Paris Getaway" })]
    [InlineData("?travelType=City", new[] { "Paris Getaway", "Rome Classic" })]
    [InlineData("?search=Rome", new[] { "Rome Classic" })]
    [InlineData("?search=Hiking", new[] { "Alps Hiking" })]
    [InlineData("?minPrice=600", new[] { "Alps Hiking", "Rome Classic" })]
    [InlineData("?maxPrice=700", new[] { "Paris Getaway", "Rome Classic" })]
    [InlineData("?minPrice=600&maxPrice=800", new[] { "Rome Classic" })]
    public async Task Filters_narrow_the_results(string query, string[] expected)
    {
        using var factory = new RegistrationFactory();
        await Seed(factory);
        using var client = CreateClient(factory);

        var page = await client.GetFromJsonAsync<JsonElement>("/api/travels" + query);
        Assert.Equal(expected, Titles(page));
    }

    [Fact]
    public async Task Start_date_range_is_inclusive()
    {
        using var factory = new RegistrationFactory();
        await Seed(factory);
        using var client = CreateClient(factory);

        var from = Today.AddDays(10).ToString("yyyy-MM-dd");
        var to = Today.AddDays(30).ToString("yyyy-MM-dd");
        var page = await client.GetFromJsonAsync<JsonElement>($"/api/travels?startFrom={from}&startTo={to}");
        Assert.Equal(new[] { "Alps Hiking", "Paris Getaway" }, Titles(page));
    }

    [Fact]
    public async Task Results_are_paginated()
    {
        using var factory = new RegistrationFactory();
        await Seed(factory);
        using var client = CreateClient(factory);

        var page = await client.GetFromJsonAsync<JsonElement>("/api/travels?page=2&pageSize=2");
        Assert.Equal(new[] { "Rome Classic" }, Titles(page));
        Assert.Equal(3, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, page.GetProperty("totalPages").GetInt32());
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?pageSize=0")]
    [InlineData("?pageSize=51")]
    [InlineData("?minPrice=-1")]
    [InlineData("?minPrice=800&maxPrice=100")]
    [InlineData("?startFrom=2030-02-01&startTo=2030-01-01")]
    public async Task Invalid_queries_are_rejected(string query)
    {
        using var factory = new RegistrationFactory();
        using var client = CreateClient(factory);
        var response = await client.GetAsync("/api/travels" + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Single_travel_is_returned_only_when_browsable()
    {
        using var factory = new RegistrationFactory();
        var ids = await Seed(factory);
        using var client = CreateClient(factory);

        var response = await client.GetAsync($"/api/travels/{ids["Rome Classic"]}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var travel = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Rome Classic", travel.GetProperty("title").GetString());
        Assert.Equal(700m, travel.GetProperty("pricePerPerson").GetDecimal());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/travels/{ids["Hidden Trip"]}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/travels/{ids["Past Trip"]}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/travels/999999")).StatusCode);
    }
}
