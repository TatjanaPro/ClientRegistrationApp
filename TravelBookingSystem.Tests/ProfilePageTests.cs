using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using Xunit;

namespace TravelBookingSystem.Tests;

public sealed class ProfilePageTests
{
    private static HttpClient Client(RegistrationFactory factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static async Task<HttpClient> SignIn(RegistrationFactory factory, string email = "owner@example.com")
    {
        var client = Client(factory);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Original", lastName = "Customer", email, phoneNumber = "+37120000000",
            password = "StrongPass1!", confirmPassword = "StrongPass1!"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login?useSessionCookies=true",
            new { email, password = "StrongPass1!" })).StatusCode);
        return client;
    }

    private static async Task<string> Html(HttpClient client)
    {
        var response = await client.GetAsync("/Profile");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static Dictionary<string, string> Fields() => new()
    {
        ["Input.FirstName"] = "Changed", ["Input.LastName"] = "Profile",
        ["Input.Email"] = "new@example.com", ["Input.PhoneNumber"] = "+37129999999"
    };

    private static async Task<HttpResponseMessage> Submit(HttpClient client, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = Regex.Match(await Html(client),
            "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        return await client.PostAsync("/Profile", new FormUrlEncodedContent(fields));
    }

    private static async Task<ApplicationUser> User(RegistrationFactory factory, string email)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.AsNoTracking().SingleAsync(u => u.Email == email);
    }

    [Fact]
    public async Task Anonymous_cannot_display_or_update_profile()
    {
        using var factory = new RegistrationFactory();
        using var client = Client(factory);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Profile")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/Profile", new FormUrlEncodedContent(Fields()))).StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.AnyAsync());
    }

    [Fact]
    public async Task Form_is_prepopulated_without_hashes_or_booking_history()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var user = await User(factory, "owner@example.com");
        var html = await Html(client);
        foreach (var value in new[] { "Original", "Customer", "owner@example.com", "+37120000000" })
            Assert.Contains($"value=\"{value}\"", html);
        Assert.DoesNotContain(user.PasswordHash!, html);
        Assert.Contains("View My Bookings", html);
        Assert.Contains("href=\"/Bookings\"", html);
        Assert.DoesNotContain("Booking Number:", html);
        Assert.Contains("Save Changes", html);
    }

    [Fact]
    public async Task Update_preserves_credentials_roles_ownership_and_cookie_session()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        using var other = await SignIn(factory, "other@example.com");
        var before = await User(factory, "owner@example.com");
        var otherBefore = await User(factory, "other@example.com");
        using (var scope = factory.Services.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await manager.AddToRoleAsync((await manager.FindByIdAsync(before.Id))!, "Admin")).Succeeded);
        }
        var fields = Fields();
        fields["Input.FirstName"] = " Changed ";
        fields["Input.Email"] = "New@Example.com";
        fields["UserId"] = otherBefore.Id;
        fields["Input.UserId"] = otherBefore.Id;
        fields["Input.PasswordHash"] = "tampered";
        fields["Input.Roles"] = "Client";
        var response = await Submit(client, fields);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith(".AspNetCore.Identity.Application="));
        var after = await User(factory, "New@Example.com");
        Assert.Equal(before.Id, after.Id);
        Assert.Equal("Changed", after.FirstName);
        Assert.Equal("Profile", after.LastName);
        Assert.Equal("New@Example.com", after.UserName);
        Assert.Equal("NEW@EXAMPLE.COM", after.NormalizedEmail);
        Assert.Equal("NEW@EXAMPLE.COM", after.NormalizedUserName);
        Assert.Equal("+37129999999", after.PhoneNumber);
        Assert.Equal(before.PasswordHash, after.PasswordHash);
        Assert.Equal(before.SecurityStamp, after.SecurityStamp);
        Assert.Equal(before.CreatedAt, after.CreatedAt);
        using (var scope = factory.Services.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.Equal(new[] { "Admin", "Client" }, (await manager.GetRolesAsync((await manager.FindByIdAsync(after.Id))!)).OrderBy(r => r));
        }
        var otherAfter = await User(factory, "other@example.com");
        Assert.Equal(otherBefore.PasswordHash, otherAfter.PasswordHash);
        Assert.Equal(otherBefore.ConcurrencyStamp, otherAfter.ConcurrencyStamp);
        Assert.Equal(otherBefore.FirstName, otherAfter.FirstName);
        Assert.Contains("Your profile has been updated", await Html(client));
        var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal("New@Example.com", (await me.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("email").GetString());
        using var login = Client(factory);
        Assert.Equal(HttpStatusCode.OK, (await login.PostAsJsonAsync("/api/auth/login?useSessionCookies=true",
            new { email = "New@Example.com", password = "StrongPass1!" })).StatusCode);
    }

    [Theory]
    [InlineData("Input.FirstName", "")]
    [InlineData("Input.LastName", "   ")]
    [InlineData("Input.Email", "")]
    [InlineData("Input.Email", "not-an-email")]
    [InlineData("Input.PhoneNumber", "invalid")]
    public async Task Invalid_fields_preserve_entered_values_and_do_not_save(string field, string value)
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var before = await User(factory, "owner@example.com");
        var fields = Fields();
        fields[field] = value;
        var response = await Submit(client, fields);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("validation-summary-errors", html);
        Assert.Contains($"value=\"{fields["Input.Email"]}\"", html);
        if (field != "Input.FirstName") Assert.Contains("value=\"Changed\"", html);
        var after = await User(factory, "owner@example.com");
        Assert.Equal(before.ConcurrencyStamp, after.ConcurrencyStamp);
        Assert.Equal(before.FirstName, after.FirstName);
        Assert.Equal(before.PhoneNumber, after.PhoneNumber);
    }

    [Theory]
    [InlineData("Input.FirstName", 101)]
    [InlineData("Input.LastName", 101)]
    [InlineData("Input.Email", 257)]
    [InlineData("Input.PhoneNumber", 31)]
    public async Task Existing_length_limits_are_enforced(string field, int length)
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var fields = Fields();
        fields[field] = new string(field == "Input.PhoneNumber" ? '1' : 'a', length);
        var response = await Submit(client, fields);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("validation-summary-errors", await response.Content.ReadAsStringAsync());
        Assert.Equal("Original", (await User(factory, "owner@example.com")).FirstName);
    }

    [Fact]
    public async Task Duplicate_email_shows_clear_error_and_preserves_input_and_both_users()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        using var other = await SignIn(factory, "other@example.com");
        var fields = Fields();
        fields["Input.Email"] = "OTHER@example.com";
        var before = await User(factory, "owner@example.com");
        var response = await Submit(client, fields);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("An account with this email already exists", html);
        Assert.Contains("value=\"Changed\"", html);
        Assert.Contains("value=\"OTHER@example.com\"", html);
        Assert.Equal(before.ConcurrencyStamp, (await User(factory, "owner@example.com")).ConcurrencyStamp);
        Assert.Equal("Original", (await User(factory, "other@example.com")).FirstName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid-token")]
    public async Task Missing_or_invalid_csrf_prevents_updates(string? token)
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        await Html(client);
        var fields = Fields();
        if (token is not null) fields["__RequestVerificationToken"] = token;
        var response = await client.PostAsync("/Profile", new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Original", (await User(factory, "owner@example.com")).FirstName);
    }

    [Fact]
    public async Task Phone_can_be_cleared()
    {
        using var factory = new RegistrationFactory();
        using var client = await SignIn(factory);
        var fields = Fields();
        fields["Input.PhoneNumber"] = "";
        Assert.Equal(HttpStatusCode.Redirect, (await Submit(client, fields)).StatusCode);
        Assert.Null((await User(factory, "new@example.com")).PhoneNumber);
    }

    [Fact]
    public async Task Persistence_failure_returns_safe_error_and_preserves_user()
    {
        using var factory = new RegistrationFactory(failProfileUpdate: true);
        using var client = await SignIn(factory);
        var before = await User(factory, "owner@example.com");
        var response = await Submit(client, Fields());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Profile updates are temporarily unavailable", html);
        Assert.DoesNotContain("Simulated", html);
        Assert.Contains("value=\"Changed\"", html);
        Assert.Equal(before.ConcurrencyStamp, (await User(factory, "owner@example.com")).ConcurrencyStamp);
    }
}
