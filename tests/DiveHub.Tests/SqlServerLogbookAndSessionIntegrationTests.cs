using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DiveHub.Application;
using DiveHub.Domain;
using DiveHub.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace DiveHub.Tests;

public sealed class SqlServerLogbookAndSessionIntegrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [SqlServerFact]
    public async Task Logbook_crud_is_owned_searchable_and_separate_from_bookings()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        using var factory = CreateFactory(database);
        await EnsureCustomerRoleAsync(factory);
        using var client = factory.CreateClient();
        var first = await RegisterAndLoginAsync(client, "logbook-one@example.test");
        var second = await RegisterAndLoginAsync(client, "logbook-two@example.test");

        var create = Request(
            HttpMethod.Post,
            "/api/customer/logbook",
            first.Token,
            Entry(17, "Lighthouse Reef"));
        using var createdResponse = await client.SendAsync(create, Ct);
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var created = await createdResponse.Content.ReadFromJsonAsync<DiveLogEntryDto>(cancellationToken: Ct);
        Assert.NotNull(created);
        Assert.NotEmpty(created.RowVersion);

        using (var otherGet = await client.SendAsync(Request(
            HttpMethod.Get,
            $"/api/customer/logbook/{created.Id}",
            second.Token), Ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, otherGet.StatusCode);
        }

        using (var otherList = await client.SendAsync(Request(
            HttpMethod.Get,
            "/api/customer/logbook?pageSize=100",
            second.Token), Ct))
        {
            var items = await otherList.Content.ReadFromJsonAsync<List<DiveLogEntryDto>>(cancellationToken: Ct);
            Assert.Empty(Assert.IsType<List<DiveLogEntryDto>>(items));
        }

        using (var search = await client.SendAsync(Request(
            HttpMethod.Get,
            "/api/customer/logbook?search=buddy&pageSize=100",
            first.Token), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, search.StatusCode);
            var items = await search.Content.ReadFromJsonAsync<List<DiveLogEntryDto>>(cancellationToken: Ct);
            Assert.Single(Assert.IsType<List<DiveLogEntryDto>>(items));
        }

        using (var stats = await client.SendAsync(Request(
            HttpMethod.Get,
            "/api/customer/logbook/stats",
            first.Token), Ct))
        {
            var value = await stats.Content.ReadFromJsonAsync<DiveLogbookStats>(cancellationToken: Ct);
            Assert.NotNull(value);
            Assert.Equal(1, value.TotalDives);
            Assert.Equal(52, value.TotalBottomTimeMinutes);
            Assert.Equal(28.4m, value.MaxDepthMeters);
        }

        var changed = Entry(17, "Lighthouse Reef Updated") with
        {
            Notes = "Updated personal notes",
            RowVersion = created.RowVersion
        };
        using var updatedResponse = await client.SendAsync(Request(
            HttpMethod.Put,
            $"/api/customer/logbook/{created.Id}",
            first.Token,
            changed), Ct);
        Assert.Equal(HttpStatusCode.OK, updatedResponse.StatusCode);
        var updated = await updatedResponse.Content.ReadFromJsonAsync<DiveLogEntryDto>(cancellationToken: Ct);
        Assert.NotNull(updated);
        Assert.NotEqual(created.RowVersion, updated.RowVersion);

        using (var staleUpdate = await client.SendAsync(Request(
            HttpMethod.Put,
            $"/api/customer/logbook/{created.Id}",
            first.Token,
            changed), Ct))
        {
            Assert.Equal(HttpStatusCode.Conflict, staleUpdate.StatusCode);
        }

        using (var otherDelete = await client.SendAsync(Request(
            HttpMethod.Delete,
            $"/api/customer/logbook/{created.Id}",
            second.Token,
            new DeleteDiveLogEntryRequest(updated.RowVersion)), Ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, otherDelete.StatusCode);
        }

        using (var deleted = await client.SendAsync(Request(
            HttpMethod.Delete,
            $"/api/customer/logbook/{created.Id}",
            first.Token,
            new DeleteDiveLogEntryRequest(updated.RowVersion)), Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DiveHubDbContext>();
        Assert.Empty(await db.DiveLogEntries.AsNoTracking().ToListAsync(Ct));
        Assert.Empty(await db.Reservations.AsNoTracking().ToListAsync(Ct));
    }

    [SqlServerFact]
    public async Task Logbook_unique_and_check_constraints_are_enforced_by_sql_server()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        await using var db = database.CreateContext();
        var user = await AddUserAsync(db, "constraint-owner@example.test");
        db.DiveLogEntries.Add(Entity(user.Id, 4, 30));
        await db.SaveChangesAsync(Ct);

        db.DiveLogEntries.Add(Entity(user.Id, 4, 31));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        db.ChangeTracker.Clear();

        db.DiveLogEntries.Add(Entity(user.Id, 5, -1));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }

    [SqlServerFact]
    public async Task Latest_migration_preserves_existing_identity_and_reservation_rows()
    {
        await using var database = await SqlServerTestDatabase.CreateEmptyAsync(Ct);
        await database.MigrateAsync("20261211205834_LimitIdentityKeyLengths", Ct);
        var userId = Guid.NewGuid();
        long reservationId;

        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO [AspNetUsers]
                    ([Id], [FullName], [UserName], [NormalizedUserName], [Email], [NormalizedEmail],
                     [EmailConfirmed], [PasswordHash], [SecurityStamp], [ConcurrencyStamp], [PhoneNumber],
                     [PhoneNumberConfirmed], [TwoFactorEnabled], [LockoutEnd], [LockoutEnabled], [AccessFailedCount])
                VALUES
                    (@userId, N'Synthetic Existing Customer', N'upgrade@example.test', N'UPGRADE@EXAMPLE.TEST',
                     N'upgrade@example.test', N'UPGRADE@EXAMPLE.TEST', 1, NULL, N'stamp', N'concurrency',
                     NULL, 0, 0, NULL, 1, 0);

                INSERT INTO [Activities] ([Name], [Description], [Kind], [Price], [Currency], [IsPublished])
                VALUES (N'Existing Dive', N'Synthetic migration fixture', 1, 50, N'EUR', 1);
                DECLARE @activityId int = CONVERT(int, SCOPE_IDENTITY());

                INSERT INTO [Reservations]
                    ([CustomerUserId], [ActivityId], [ActivityDate], [ParticipantCount], [Status], [PaymentStatus],
                     [UnitPrice], [TotalPrice], [Currency], [CustomerNotes], [CreatedAtUtc])
                VALUES
                    (@userId, @activityId, '2026-12-01', 1, 0, 0, 50, 50, N'EUR', N'Synthetic existing row', SYSUTCDATETIME());
                SELECT CONVERT(bigint, SCOPE_IDENTITY());
                """;
            command.Parameters.AddWithValue("@userId", userId);
            reservationId = Convert.ToInt64(await command.ExecuteScalarAsync(Ct));
        }

        await database.MigrateAsync(null, Ct);
        await using var db = database.CreateContext();
        var user = await db.Users.AsNoTracking().SingleAsync(x => x.Id == userId, Ct);
        Assert.True(user.IsActive);
        Assert.Equal("Synthetic Existing Customer", user.FullName);
        Assert.True(await db.Reservations.AsNoTracking().AnyAsync(x => x.Id == reservationId, Ct));
        Assert.True(await db.Database.CanConnectAsync(Ct));
    }

    [SqlServerFact]
    public async Task Existing_tokens_are_revoked_after_password_stamp_deactivation_and_role_changes()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        using var factory = CreateFactory(database);
        await EnsureCustomerRoleAsync(factory);
        using var client = factory.CreateClient();
        const string email = "revocation@example.test";
        const string original = "CustomerPassword123";
        var login = await RegisterAndLoginAsync(client, email, original);
        await AssertAuthorizedAsync(client, login.Token);

        await WithUserManagerAsync(factory, email, async (users, user) =>
        {
            var resetToken = await users.GeneratePasswordResetTokenAsync(user);
            Assert.True((await users.ResetPasswordAsync(user, resetToken, "ResetPassword123")).Succeeded);
        });
        await AssertRevokedAsync(client, login.Token);

        login = await LoginAsync(client, email, "ResetPassword123");
        await WithUserManagerAsync(factory, email, async (users, user) =>
            Assert.True((await users.ChangePasswordAsync(user, "ResetPassword123", "ChangedPassword123")).Succeeded));
        await AssertRevokedAsync(client, login.Token);

        login = await LoginAsync(client, email, "ChangedPassword123");
        await WithUserManagerAsync(factory, email, async (users, user) =>
            Assert.True((await users.UpdateSecurityStampAsync(user)).Succeeded));
        await AssertRevokedAsync(client, login.Token);

        login = await LoginAsync(client, email, "ChangedPassword123");
        await WithUserManagerAsync(factory, email, async (users, user) =>
        {
            user.IsActive = false;
            Assert.True((await users.UpdateAsync(user)).Succeeded);
        });
        await AssertRevokedAsync(client, login.Token);
        using (var inactiveLogin = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, "ChangedPassword123"),
            Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, inactiveLogin.StatusCode);
        }

        await WithUserManagerAsync(factory, email, async (users, user) =>
        {
            user.IsActive = true;
            Assert.True((await users.UpdateAsync(user)).Succeeded);
        });
        login = await LoginAsync(client, email, "ChangedPassword123");
        await WithUserManagerAsync(factory, email, async (users, user) =>
            Assert.True((await users.RemoveFromRoleAsync(user, "Customer")).Succeeded));
        await AssertRevokedAsync(client, login.Token);
    }

    private static WebApplicationFactory<Program> CreateFactory(SqlServerTestDatabase database) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DiveHub"] = database.ConnectionString
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DiveHubDbContext>();
                services.RemoveAll<DbContextOptions<DiveHubDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<DiveHubDbContext>>();
                services.AddDbContext<DiveHubDbContext>(options => options.UseSqlServer(database.ConnectionString));
                services.AddLogging(logging => logging.ClearProviders());
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
            });
        });

    private static async Task EnsureCustomerRoleAsync(WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roles.RoleExistsAsync("Customer"))
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>("Customer"))).Succeeded);
    }

    private static async Task<(Guid Id, string Token)> RegisterAndLoginAsync(
        HttpClient client,
        string email,
        string password = "CustomerPassword123")
    {
        using var registration = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("Synthetic Logbook Customer", email, password),
            Ct);
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        return await LoginAsync(client, email, password);
    }

    private static async Task<(Guid Id, string Token)> LoginAsync(HttpClient client, string email, string password)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, password),
            Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken: Ct);
        Assert.NotNull(token);
        Assert.False(string.IsNullOrWhiteSpace(token.AccessToken));

        using var profile = await client.SendAsync(Request(HttpMethod.Get, "/api/auth/me", token.AccessToken), Ct);
        var account = await profile.Content.ReadFromJsonAsync<AccountProfile>(cancellationToken: Ct);
        Assert.NotNull(account);
        return (account.Id, token.AccessToken);
    }

    private static async Task AssertAuthorizedAsync(HttpClient client, string token)
    {
        using var response = await client.SendAsync(Request(HttpMethod.Get, "/api/auth/me", token), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task AssertRevokedAsync(HttpClient client, string token)
    {
        using var response = await client.SendAsync(Request(HttpMethod.Get, "/api/auth/me", token), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task WithUserManagerAsync(
        WebApplicationFactory<Program> factory,
        string email,
        Func<UserManager<ApplicationUser>, ApplicationUser, Task> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        await action(users, user);
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return request;
    }

    private static SaveDiveLogEntryRequest Entry(int number, string site) => new(
        number,
        new DateOnly(2026, 11, 30),
        site,
        "Kaş",
        new TimeOnly(10, 15),
        new TimeOnly(11, 7),
        28.4m,
        52,
        90,
        22.5m,
        18m,
        "EAN32",
        210,
        65,
        "Wet",
        "Full",
        5m,
        6m,
        "12 L aluminium cylinder",
        "Synthetic Buddy",
        "Synthetic Instructor",
        "Calm sea",
        "Buddy check completed");

    private static DiveLogEntry Entity(Guid userId, int number, int bottomTime) => new()
    {
        UserId = userId,
        DiveNumber = number,
        DiveDate = new DateOnly(2026, 11, 1),
        DiveSite = "Synthetic Constraint Site",
        MaxDepthMeters = 18,
        BottomTimeMinutes = bottomTime
    };

    private static async Task<ApplicationUser> AddUserAsync(DiveHubDbContext db, string email)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            FullName = "Synthetic Constraint Owner",
            SecurityStamp = Guid.NewGuid().ToString("N"),
            ConcurrencyStamp = Guid.NewGuid().ToString("N")
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        return user;
    }

    private sealed record TokenResponse(string AccessToken, long ExpiresIn);
    private sealed record AccountProfile(Guid Id, string[] Roles);
}
