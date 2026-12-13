using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MySqlConnector;
using TravelBookingSystem.Data;
using TravelBookingSystem.Models;
using TravelBookingSystem.Services;
using Xunit;

namespace TravelBookingSystem.Tests;

public sealed class MySqlMigrationFactAttribute : FactAttribute
{
    public MySqlMigrationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("TBS_ALLOW_TEST_DATABASE_CREATION") != "1" ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TBS_MIGRATION_TEST_SERVER")))
            Skip = "Requires explicit opt-in and a dedicated disposable MySQL test server; never use travel_booking_db.";
    }
}

public sealed class BookingMigrationTests
{
    private const string Initial = "20261015203124_InitialCreate";
    private const string Previous = "20261207164304_AddBookingFieldLengths";
    private const string Repair = "20261213090000_RepairBookingSchema";

    [Fact]
    public void MySql_model_snapshot_matches_and_upgrade_script_has_no_table_or_column_deletion()
    {
        using var db = new ApplicationDbContext(Options("Server=127.0.0.1;Port=1;Database=offline_only;User ID=unused;"));
        Assert.False(db.Database.HasPendingModelChanges());
        var sql = db.GetService<IMigrator>().GenerateScript();
        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DROP COLUMN", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TRUNCATE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SIGNAL SQLSTATE '45000'", sql);
        Assert.Contains("WHEN 'pending' THEN 0", sql);
        Assert.Contains("WHEN 'confirmed' THEN 1", sql);
        Assert.Contains("WHEN 'cancelled' THEN 2", sql);
        Assert.Contains("WHEN 'completed' THEN 3", sql);
        Assert.Equal(0, (int)BookingStatus.Pending);
        Assert.Equal(3, (int)BookingStatus.Completed);
    }

    [MySqlMigrationFact]
    public async Task Fresh_chain_and_real_booking_service_work_after_migration()
    {
        await using var test = await TestDatabase.Create();
        await test.Db.Database.MigrateAsync();
        Assert.Equal(9, (await test.Db.Database.GetAppliedMigrationsAsync()).Count());
        await AssertSchema(test);
        var seed = await SeedUserAndTravel(test.Db);
        var service = new BookingService(test.Db);
        var booking = await service.CreateBookingAsync(seed.UserId, seed.TravelId, 2);
        Assert.Equal(200m, booking.TotalPrice);
        Assert.Equal(BookingStatus.Pending, booking.Status);
        test.Db.Travellers.Add(new Traveller { BookingId = booking.Id, FirstName = "Test", LastName = "Passenger", DateOfBirth = new DateTime(1990, 1, 1) });
        await test.Db.SaveChangesAsync();
        test.Db.ChangeTracker.Clear();
        var stored = await test.Db.Bookings.Include(b => b.Travellers).Include(b => b.Travel).SingleAsync();
        Assert.Equal(2, stored.PersonCount);
        Assert.Equal(seed.UserId, stored.UserId);
        Assert.Equal(seed.TravelId, stored.Travel.Id);
        Assert.Single(stored.Travellers);
        // Re-running migrations neither changes data nor reapplies the repair.
        await test.Db.Database.MigrateAsync();
        Assert.Equal(1, await test.Db.Bookings.CountAsync());
    }

    [MySqlMigrationFact]
    public async Task Api_registration_login_booking_creation_and_retrieval_use_the_migrated_schema()
    {
        await using var test = await TestDatabase.Create();
        await test.Db.Database.MigrateAsync();
        var seed = await SeedUserAndTravel(test.Db);
        using var factory = new MigratedApiFactory(test.Connection);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Api", lastName = "Customer", email = "api@example.com",
            password = "StrongPass1!", confirmPassword = "StrongPass1!"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login?useSessionCookies=true",
            new { email = "api@example.com", password = "StrongPass1!" })).StatusCode);
        var created = await client.PostAsJsonAsync("/api/bookings", new { travelId = seed.TravelId, personCount = 2 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        var response = await client.GetAsync($"/api/bookings/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var booking = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, booking.GetProperty("personCount").GetInt32());
        Assert.Equal(200m, booking.GetProperty("totalPrice").GetDecimal());
        Assert.Equal("Pending", booking.GetProperty("status").GetString());
    }

    [MySqlMigrationFact]
    public async Task Latest_legacy_schema_stops_on_lost_counts_then_preserves_verified_data_and_all_statuses()
    {
        await using var test = await TestDatabase.Create();
        await LegacyLatest(test, removeCount: true);
        var seed = await SeedUserAndTravel(test.Db);
        var statuses = new[] { "Pending", "Confirmed", "Cancelled", "Completed", "0", "1", "2", "3" };
        for (var i = 0; i < statuses.Length; i++) await InsertBooking(test, seed, i + 1, statuses[i]);
        test.Db.Travellers.Add(new Traveller { BookingId = 1, FirstName = "Kept", LastName = "Passenger", DateOfBirth = new DateTime(1990, 1, 1) });
        await test.Db.SaveChangesAsync();
        var beforeKeys = await KeysAndIndexes(test);
        var beforeRelationships = await Relationships(test);
        var failure = await Assert.ThrowsAsync<MySqlException>(() => test.Db.Database.MigrateAsync());
        Assert.Contains("verify PersonCount", failure.Message);
        Assert.Contains("1,2,3,4,5,6,7,8", failure.Message);
        Assert.DoesNotContain(Repair, await test.Db.Database.GetAppliedMigrationsAsync());
        Assert.Equal("Pending", await Scalar(test, "SELECT Status FROM Bookings WHERE Id=1"));
        Assert.Equal(8L, Convert.ToInt64(await Scalar(test, "SELECT COUNT(*) FROM Bookings WHERE PersonCount IS NULL")));

        // Test fixture knows the original reservation was for 3 people. This is not an inference
        // from the single completed passenger record or today's price. Real data needs owner review.
        await test.Db.Database.ExecuteSqlRawAsync("UPDATE Bookings SET PersonCount=3");
        await test.Db.Database.MigrateAsync();
        test.Db.ChangeTracker.Clear();
        var bookings = await test.Db.Bookings.OrderBy(b => b.Id).ToArrayAsync();
        Assert.Equal(statuses.Length, bookings.Length);
        for (var i = 0; i < bookings.Length; i++)
        {
            Assert.Equal((BookingStatus)(i % 4), bookings[i].Status);
            Assert.Equal(3, bookings[i].PersonCount);
            Assert.Equal($"BK-LEGACY-{i + 1}", bookings[i].BookingNumber);
            Assert.Equal(300m, bookings[i].TotalPrice);
            Assert.Equal(seed.UserId, bookings[i].UserId);
        }
        Assert.Equal(beforeKeys, await KeysAndIndexes(test));
        Assert.Equal(beforeRelationships, await Relationships(test));
        Assert.Equal(seed.PasswordHash, (await test.Db.Users.SingleAsync()).PasswordHash);
        Assert.Equal(1, await test.Db.Travellers.CountAsync());
        Assert.Equal(1, await test.Db.Travels.CountAsync());
        Assert.Equal(1, await test.Db.UserRoles.CountAsync());
        await AssertSchema(test);
    }

    [MySqlMigrationFact]
    public async Task Initial_populated_database_maps_status_safely_and_requires_confirmed_counts()
    {
        await using var test = await TestDatabase.Create();
        await test.Db.GetService<IMigrator>().MigrateAsync(Initial);
        var seed = await SeedUserAndTravel(test.Db);
        await InsertBooking(test, seed, 1, "Confirmed");
        var failure = await Assert.ThrowsAsync<MySqlException>(() => test.Db.Database.MigrateAsync());
        Assert.Contains("verify PersonCount", failure.Message);
        Assert.Equal("1", Convert.ToString(await Scalar(test, "SELECT Status FROM Bookings WHERE Id=1")));
        Assert.Equal(DBNull.Value, await Scalar(test, "SELECT PersonCount FROM Bookings WHERE Id=1"));
        await test.Db.Database.ExecuteSqlRawAsync("UPDATE Bookings SET PersonCount=3 WHERE Id=1");
        await test.Db.Database.MigrateAsync();
        Assert.Equal(BookingStatus.Confirmed, (await test.Db.Bookings.SingleAsync()).Status);
        Assert.Equal(3, (await test.Db.Bookings.SingleAsync()).PersonCount);
    }

    [MySqlMigrationFact]
    public async Task Recorded_person_count_survives_the_historical_migration_that_used_to_drop_it()
    {
        await using var test = await TestDatabase.Create();
        await test.Db.GetService<IMigrator>().MigrateAsync("20261108174238_FixBookingPersonCount");
        var seed = await SeedUserAndTravel(test.Db);
        await test.Db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Bookings (Id,BookingNumber,UserId,TravelId,TotalPrice,Status,CreatedAt,PersonCount) VALUES (1,'BK-RECORDED',{seed.UserId},{seed.TravelId},300,1,{DateTime.UtcNow},3)");
        await test.Db.Database.MigrateAsync();
        Assert.Equal(3, (await test.Db.Bookings.SingleAsync()).PersonCount);
        Assert.Equal(BookingStatus.Confirmed, (await test.Db.Bookings.SingleAsync()).Status);
    }

    [MySqlMigrationFact]
    public async Task Unknown_statuses_and_overlong_references_fail_before_modifying_booking_values()
    {
        foreach (var target in new[] { Initial, Previous })
        foreach (var scenario in new[] { "unknown-status", "numeric-out-of-range", "overlong-reference" })
        {
            await using var test = await TestDatabase.Create();
            await test.Db.GetService<IMigrator>().MigrateAsync(target);
            var seed = await SeedUserAndTravel(test.Db);
            var status = scenario switch { "unknown-status" => "Mystery", "numeric-out-of-range" => "4", _ => "Pending" };
            var reference = scenario == "overlong-reference" ? new string('B', 51) : "BK-UNKNOWN";
            await InsertBooking(test, seed, 1, status, reference);
            var failure = await Assert.ThrowsAsync<MySqlException>(() => test.Db.Database.MigrateAsync());
            Assert.Contains(scenario == "overlong-reference" ? "exceeds 50" : "unknown status", failure.Message);
            Assert.Contains("1", failure.Message);
            Assert.Equal(status, await Scalar(test, "SELECT Status FROM Bookings WHERE Id=1"));
            Assert.Equal(reference, await Scalar(test, "SELECT BookingNumber FROM Bookings WHERE Id=1"));
            Assert.DoesNotContain(Repair, await test.Db.Database.GetAppliedMigrationsAsync());
        }
    }

    [MySqlMigrationFact]
    public async Task Counts_outside_rules_or_below_recorded_travellers_are_rejected_without_guessing()
    {
        foreach (var count in new[] { 0, 101, 1 })
        {
            await using var test = await TestDatabase.Create();
            await LegacyLatest(test);
            var seed = await SeedUserAndTravel(test.Db);
            await InsertBooking(test, seed, 1, "Pending");
            await test.Db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Bookings SET PersonCount={count} WHERE Id=1");
            for (var i = 0; i < 2; i++) test.Db.Travellers.Add(new Traveller { BookingId = 1, FirstName = "Test", LastName = "Passenger", DateOfBirth = new DateTime(1990, 1, 1) });
            await test.Db.SaveChangesAsync();
            var failure = await Assert.ThrowsAsync<MySqlException>(() => test.Db.Database.MigrateAsync());
            Assert.Contains("verify PersonCount", failure.Message);
            Assert.Equal(count, Convert.ToInt32(await Scalar(test, "SELECT PersonCount FROM Bookings WHERE Id=1")));
            Assert.Equal(2, await test.Db.Travellers.CountAsync());
        }
    }

    private static async Task LegacyLatest(TestDatabase test, bool removeCount = false)
    {
        await test.Db.GetService<IMigrator>().MigrateAsync(Previous);
        if (removeCount)
            // Fixture only, before inserting any booking: emulate databases that applied the old DROP.
            await test.Db.Database.ExecuteSqlRawAsync("ALTER TABLE Bookings DROP COLUMN PersonCount");
    }

    private static async Task<(string UserId, int TravelId, string PasswordHash)> SeedUserAndTravel(ApplicationDbContext db)
    {
        var user = new ApplicationUser { FirstName = "Existing", LastName = "Customer", Email = "existing@example.com", UserName = "existing@example.com", NormalizedEmail = "EXISTING@EXAMPLE.COM", NormalizedUserName = "EXISTING@EXAMPLE.COM" };
        user.PasswordHash = new PasswordHasher<ApplicationUser>().HashPassword(user, "ExistingPass1!");
        var travel = new Travel { Title = "Existing trip", Destination = "Riga", TravelType = "City", StartDate = DateTime.UtcNow.AddDays(10), EndDate = DateTime.UtcNow.AddDays(12), PricePerPerson = 100m, Capacity = 100 };
        var role = new IdentityRole("Client") { NormalizedName = "CLIENT" };
        db.Users.Add(user); db.Travels.Add(travel); db.Roles.Add(role);
        db.UserRoles.Add(new IdentityUserRole<string> { UserId = user.Id, RoleId = role.Id });
        await db.SaveChangesAsync();
        return (user.Id, travel.Id, user.PasswordHash);
    }

    private static Task InsertBooking(TestDatabase test, (string UserId, int TravelId, string PasswordHash) seed, int id, string status, string? reference = null)
        => test.Db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Bookings (Id,BookingNumber,UserId,TravelId,TotalPrice,Status,CreatedAt) VALUES ({id},{reference ?? $"BK-LEGACY-{id}"},{seed.UserId},{seed.TravelId},300,{status},{DateTime.UtcNow})");

    private static async Task<object?> Scalar(TestDatabase test, string sql)
    {
        await using var connection = new MySqlConnection(test.Connection);
        await connection.OpenAsync();
        await using var command = new MySqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    private static async Task AssertSchema(TestDatabase test)
    {
        Assert.Equal("int", await Scalar(test, "SELECT DATA_TYPE FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='Bookings' AND COLUMN_NAME='PersonCount'"));
        Assert.Equal("NO", await Scalar(test, "SELECT IS_NULLABLE FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='Bookings' AND COLUMN_NAME='PersonCount'"));
        Assert.Equal("int", await Scalar(test, "SELECT DATA_TYPE FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='Bookings' AND COLUMN_NAME='Status'"));
        Assert.Equal(50L, Convert.ToInt64(await Scalar(test, "SELECT CHARACTER_MAXIMUM_LENGTH FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='Bookings' AND COLUMN_NAME='BookingNumber'")));
    }

    private static Task<object?> KeysAndIndexes(TestDatabase test) => Scalar(test, "SELECT GROUP_CONCAT(CONCAT(INDEX_NAME,':',COLUMN_NAME,':',NON_UNIQUE) ORDER BY INDEX_NAME,SEQ_IN_INDEX) FROM information_schema.STATISTICS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='Bookings'");

    private static Task<object?> Relationships(TestDatabase test) => Scalar(test, "SELECT GROUP_CONCAT(CONCAT(TABLE_NAME,':',CONSTRAINT_NAME,':',COLUMN_NAME,':',REFERENCED_TABLE_NAME,':',REFERENCED_COLUMN_NAME) ORDER BY TABLE_NAME,CONSTRAINT_NAME) FROM information_schema.KEY_COLUMN_USAGE WHERE TABLE_SCHEMA=DATABASE() AND REFERENCED_TABLE_NAME IS NOT NULL");

    private static DbContextOptions<ApplicationDbContext> Options(string connection) => new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseMySql(connection, new MySqlServerVersion(new Version(8, 1, 0))).Options;

    private sealed class MigratedApiFactory(string connection) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
                services.AddDbContext<ApplicationDbContext>(options => options.UseMySql(connection, new MySqlServerVersion(new Version(8, 1, 0))));
            });
        }
        protected override IHost CreateHost(IHostBuilder builder)
        {
            builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connection }));
            return base.CreateHost(builder);
        }
    }

    private sealed class TestDatabase : IAsyncDisposable
    {
        public required string Connection { get; init; }
        public required ApplicationDbContext Db { get; init; }
        public static async Task<TestDatabase> Create()
        {
            var server = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("TBS_MIGRATION_TEST_SERVER")
                ?? throw new InvalidOperationException("A dedicated disposable test server is required."));
            if (server.Database.Length != 0) throw new InvalidOperationException("Supply a dedicated test server without a database name. Never use application credentials.");
            server.Pooling = false;
            // Pomelo includes this name in a MySQL advisory lock (maximum 64 characters).
            var name = "tbs_mig_" + Guid.NewGuid().ToString("N");
            await using (var admin = new MySqlConnection(server.ConnectionString))
            {
                await admin.OpenAsync();
                await new MySqlCommand($"CREATE DATABASE `{name}` CHARACTER SET utf8mb4", admin).ExecuteNonQueryAsync();
            }
            server.Database = name;
            return new TestDatabase { Connection = server.ConnectionString, Db = new ApplicationDbContext(Options(server.ConnectionString)) };
        }
        // Leave generated test schemas for inspection; never drop a supplied database.
        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
}
