using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using Xunit;

namespace TravelBookingSystem.Tests;

public sealed class AdminTravelTests
{
    private static readonly DateTime Today = DateTime.UtcNow.Date;

    private static HttpClient Client(RegistrationFactory factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static Dictionary<string, object?> ValidTravel() => new()
    {
        ["title"] = "Riga Weekend",
        ["destination"] = "Riga",
        ["description"] = "Old town and the Central Market.",
        ["travelType"] = "City",
        ["startDate"] = Today.AddDays(30),
        ["endDate"] = Today.AddDays(33),
        ["pricePerPerson"] = 349.99m,
        ["capacity"] = 12,
        ["imageUrl"] = "https://example.com/riga.jpg",
        ["isActive"] = true
    };

    /// <summary>Registers a user, optionally grants Admin, logs in with a session cookie.</summary>
    private static async Task<(HttpClient Client, string UserId)> SignIn(
        RegistrationFactory factory, bool admin, string email = "admin@example.com")
    {
        var client = Client(factory);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Ada", lastName = "Admin", email,
            password = "StrongPass1!", confirmPassword = "StrongPass1!"
        })).StatusCode);

        string userId;
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByEmailAsync(email))!;
            userId = user.Id;
            // Only test setup grants Admin.
            if (admin) Assert.True((await users.AddToRoleAsync(user, "Admin")).Succeeded);
        }

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login?useSessionCookies=true",
            new { email, password = "StrongPass1!" })).StatusCode);
        return (client, userId);
    }

    private static async Task<string> Token(HttpClient client)
    {
        var response = await client.GetAsync("/api/auth/antiforgery");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requestToken").GetString()!;
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url,
        object? body, string? token)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (token is not null) request.Headers.Add("X-CSRF-TOKEN", token);
        return client.SendAsync(request);
    }

    private static async Task<Travel?> Find(RegistrationFactory factory, int id)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .Travels.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id);
    }

    private static async Task<int> SeedTravel(RegistrationFactory factory, string? bookedByUserId = null,
        int travellers = 0)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var travel = new Travel
        {
            Title = "Existing", Destination = "Tallinn", Description = "d", TravelType = "City",
            StartDate = Today.AddDays(10), EndDate = Today.AddDays(12),
            PricePerPerson = 100m, Capacity = 10, ImageUrl = "", IsActive = true
        };
        db.Travels.Add(travel);
        if (bookedByUserId is not null)
        {
            var booking = new Booking
            {
                BookingNumber = "BK-0001", UserId = bookedByUserId, Travel = travel, TotalPrice = 100m
            };
            for (var i = 0; i < travellers; i++)
                booking.Travellers.Add(new Traveller { FirstName = "T", LastName = $"{i}", DateOfBirth = new DateTime(1990, 1, 1) });
            db.Bookings.Add(booking);
        }
        await db.SaveChangesAsync();
        return travel.Id;
    }

    [Theory]
    [InlineData("lv-LV")]
    [InlineData("en-US")]
    public async Task Admin_can_create_read_update_and_delete_a_travel(string culture)
    {
        using var cultureScope = new TestCultureScope(culture);
        using var factory = new RegistrationFactory();
        var (client, _) = await SignIn(factory, admin: true);
        using var _client = client;

        var body = ValidTravel();
        body["title"] = "  Riga Weekend  ";
        var create = await Send(client, HttpMethod.Post, "/api/admin/travels", body, await Token(client));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.True(create.Headers.CacheControl?.NoStore);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetInt32();
        Assert.Equal("Riga Weekend", created.GetProperty("title").GetString());
        Assert.Equal(0, created.GetProperty("bookingCount").GetInt32());
        Assert.EndsWith($"/api/admin/travels/{id}", create.Headers.Location!.ToString());

        var read = await client.GetFromJsonAsync<JsonElement>($"/api/admin/travels/{id}");
        Assert.Equal(349.99m, read.GetProperty("pricePerPerson").GetDecimal());

        var update = ValidTravel();
        update["title"] = "Riga Long Weekend";
        update["capacity"] = 20;
        update["isActive"] = false;
        Assert.Equal(HttpStatusCode.NoContent,
            (await Send(client, HttpMethod.Put, $"/api/admin/travels/{id}", update, await Token(client))).StatusCode);
        var stored = (await Find(factory, id))!;
        Assert.Equal("Riga Long Weekend", stored.Title);
        Assert.Equal(20, stored.Capacity);
        Assert.False(stored.IsActive);

        // Inactive travels are hidden from the public catalogue but still visible to admins.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/travels/{id}")).StatusCode);
        var list = await client.GetFromJsonAsync<JsonElement>("/api/admin/travels");
        Assert.Contains(list.GetProperty("items").EnumerateArray(), t => t.GetProperty("id").GetInt32() == id);

        Assert.Equal(HttpStatusCode.NoContent,
            (await Send(client, HttpMethod.Delete, $"/api/admin/travels/{id}", null, await Token(client))).StatusCode);
        Assert.Null(await Find(factory, id));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/admin/travels/{id}")).StatusCode);
    }

    [Fact]
    public async Task Anonymous_users_are_rejected()
    {
        using var factory = new RegistrationFactory();
        var id = await SeedTravel(factory);
        using var client = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/travels")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Send(client, HttpMethod.Post, "/api/admin/travels", ValidTravel(), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Send(client, HttpMethod.Delete, $"/api/admin/travels/{id}", null, null)).StatusCode);
        Assert.NotNull(await Find(factory, id));
    }

    [Fact]
    public async Task Clients_without_admin_role_are_forbidden()
    {
        using var factory = new RegistrationFactory();
        var id = await SeedTravel(factory);
        var (client, _) = await SignIn(factory, admin: false, email: "client@example.com");
        using var _client = client;
        var token = await Token(client);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/travels")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Send(client, HttpMethod.Post, "/api/admin/travels", ValidTravel(), token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Send(client, HttpMethod.Put, $"/api/admin/travels/{id}", ValidTravel(), token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Send(client, HttpMethod.Delete, $"/api/admin/travels/{id}", null, token)).StatusCode);
        Assert.Equal("Existing", (await Find(factory, id))!.Title);
    }

    [Fact]
    public async Task Bearer_token_admins_are_rejected_because_cookie_session_is_required()
    {
        using var factory = new RegistrationFactory();
        var (client, _) = await SignIn(factory, admin: true);
        using var _client = client;
        using var bearer = Client(factory);
        var tokens = await (await bearer.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.com", password = "StrongPass1!" })).Content.ReadFromJsonAsync<JsonElement>();
        bearer.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Send(bearer, HttpMethod.Post, "/api/admin/travels", ValidTravel(), null)).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("bad-token")]
    public async Task Missing_or_invalid_csrf_prevents_changes(string? token)
    {
        using var factory = new RegistrationFactory();
        var id = await SeedTravel(factory);
        var (client, _) = await SignIn(factory, admin: true);
        using var _client = client;
        await Token(client);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(client, HttpMethod.Post, "/api/admin/travels", ValidTravel(), token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(client, HttpMethod.Put, $"/api/admin/travels/{id}", ValidTravel(), token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(client, HttpMethod.Delete, $"/api/admin/travels/{id}", null, token)).StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal("Existing", (await db.Travels.SingleAsync()).Title);
    }

    [Theory]
    [InlineData("title", "")]
    [InlineData("title", "   ")]
    [InlineData("destination", null)]
    [InlineData("travelType", "")]
    [InlineData("startDate", null)]
    [InlineData("endDate", null)]
    [InlineData("pricePerPerson", null)]
    [InlineData("pricePerPerson", 0)]
    [InlineData("pricePerPerson", -5)]
    [InlineData("pricePerPerson", 10.555)]
    [InlineData("capacity", 0)]
    [InlineData("capacity", 10001)]
    [InlineData("imageUrl", "not a url")]
    [InlineData("imageUrl", "javascript:alert(1)")]
    public async Task Invalid_fields_are_rejected_without_saving(string field, object? value)
    {
        using var factory = new RegistrationFactory();
        var (client, _) = await SignIn(factory, admin: true);
        using var _client = client;
        var body = ValidTravel();
        body[field] = value is double d ? (decimal)d : value;
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(client, HttpMethod.Post, "/api/admin/travels", body, await Token(client))).StatusCode);

        using var scope = factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Travels.AnyAsync());
    }

    [Theory]
    [InlineData("title", 301)]
    [InlineData("destination", 301)]
    [InlineData("description", 1501)]
    [InlineData("travelType", 201)]
    public async Task Excessive_lengths_are_rejected(string field, int length)
    {
        using var factory = new RegistrationFactory();
        var (client, _) = await SignIn(factory, admin: true);
        using var _client = client;
        var body = ValidTravel();
        body[field] = new string('a', length);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(client, HttpMethod.Post, "/api/admin/travels", body, await Token(client))).StatusCode);
    }

    [Fact]
    public async Task End_date_before_start_and_past_start_on_create_are_rejected()
    {
        using var factory = new RegistrationFactory();
        var (client, _) = await SignIn(factory, admin: true);
        using var _client = client;

        var reversed = ValidTravel();
        reversed["endDate"] = Today.AddDays(29);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(client, HttpMethod.Post, "/api/admin/travels", reversed, await Token(client))).StatusCode);

        var past = ValidTravel();
        past["startDate"] = Today.AddDays(-1);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(client, HttpMethod.Post, "/api/admin/travels", past, await Token(client))).StatusCode);
    }

    [Fact]
    public async Task Update_and_delete_of_unknown_travel_return_not_found()
    {
        using var factory = new RegistrationFactory();
        var (client, _) = await SignIn(factory, admin: true);
        using var _client = client;
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(client, HttpMethod.Put, "/api/admin/travels/999999", ValidTravel(), await Token(client))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(client, HttpMethod.Delete, "/api/admin/travels/999999", null, await Token(client))).StatusCode);
    }

    [Fact]
    public async Task Travel_with_bookings_cannot_be_deleted_and_bookings_survive()
    {
        using var factory = new RegistrationFactory();
        var (client, userId) = await SignIn(factory, admin: true);
        using var _client = client;
        var id = await SeedTravel(factory, bookedByUserId: userId, travellers: 2);

        var response = await Send(client, HttpMethod.Delete, $"/api/admin/travels/{id}", null, await Token(client));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.NotNull(await Find(factory, id));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.Bookings.CountAsync(b => b.TravelId == id));
        Assert.Equal(2, await db.Travellers.CountAsync());
    }

    [Fact]
    public async Task Capacity_cannot_drop_below_booked_travellers()
    {
        using var factory = new RegistrationFactory();
        var (client, userId) = await SignIn(factory, admin: true);
        using var _client = client;
        var id = await SeedTravel(factory, bookedByUserId: userId, travellers: 3);

        var body = ValidTravel();
        body["capacity"] = 2;
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(client, HttpMethod.Put, $"/api/admin/travels/{id}", body, await Token(client))).StatusCode);
        Assert.Equal(10, (await Find(factory, id))!.Capacity);

        body["capacity"] = 3;
        Assert.Equal(HttpStatusCode.NoContent,
            (await Send(client, HttpMethod.Put, $"/api/admin/travels/{id}", body, await Token(client))).StatusCode);
        Assert.Equal(3, (await Find(factory, id))!.Capacity);
    }
}
