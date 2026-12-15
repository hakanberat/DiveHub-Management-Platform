using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DiveHub.Application;
using DiveHub.Domain;
using DiveHub.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace DiveHub.Tests;

public sealed class SqlServerAuthenticationIntegrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [SqlServerFact]
    public async Task Customer_and_admin_authentication_work_with_real_sql_server()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<DiveHubDbContext>();
                    services.RemoveAll<DbContextOptions<DiveHubDbContext>>();
                    services.RemoveAll<IDbContextOptionsConfiguration<DiveHubDbContext>>();
                    services.AddDbContext<DiveHubDbContext>(options =>
                        options.UseSqlServer(database.ConnectionString));
                    services.AddLogging(logging => logging.ClearProviders());
                    services.AddDataProtection().UseEphemeralDataProtectionProvider();
                });
            });

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider
                .GetRequiredService<DiveHubDbContext>();
            var actualTarget = new SqlConnectionStringBuilder(
                context.Database.GetConnectionString()).InitialCatalog;
            Assert.Equal(database.DatabaseName, actualTarget);

            var roles = scope.ServiceProvider
                .GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            await EnsureRoleAsync(roles, "Customer");
            await EnsureRoleAsync(roles, "Admin");

            var users = scope.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();
            var admin = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = "synthetic-admin@example.test",
                Email = "synthetic-admin@example.test",
                EmailConfirmed = true,
                FullName = "Synthetic Admin"
            };
            Assert.True((await users.CreateAsync(admin, "AdminPassword123")).Succeeded);
            Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        }

        using var client = factory.CreateClient();
        const string customerEmail = "synthetic-customer@example.test";
        const string customerPassword = "CustomerPassword123";

        using (var registration = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "Synthetic Customer",
                customerEmail,
                customerPassword),
            Ct))
        {
            Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        }

        var customerProfile = await LoginAndGetProfileAsync(
            client,
            customerEmail,
            customerPassword);
        Assert.Contains("Customer", customerProfile.Roles);
        Assert.DoesNotContain("Admin", customerProfile.Roles);

        var adminProfile = await LoginAndGetProfileAsync(
            client,
            "synthetic-admin@example.test",
            "AdminPassword123");
        Assert.Contains("Admin", adminProfile.Roles);
    }

    private static async Task EnsureRoleAsync(
        RoleManager<IdentityRole<Guid>> roles,
        string name)
    {
        if (await roles.RoleExistsAsync(name))
            return;

        var result = await roles.CreateAsync(new IdentityRole<Guid>
        {
            Id = Guid.NewGuid(),
            Name = name
        });
        Assert.True(
            result.Succeeded,
            string.Join("; ", result.Errors.Select(x => $"{x.Code}: {x.Description}")));
    }

    private static async Task<AccountProfile> LoginAndGetProfileAsync(
        HttpClient client,
        string email,
        string password)
    {
        using var login = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, password),
            Ct);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = await login.Content.ReadFromJsonAsync<TokenResponse>(
            cancellationToken: Ct);
        Assert.NotNull(token);
        Assert.False(string.IsNullOrWhiteSpace(token.AccessToken));

        using var profileRequest = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/auth/me");
        profileRequest.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token.AccessToken);
        using var profileResponse = await client.SendAsync(profileRequest, Ct);
        Assert.Equal(HttpStatusCode.OK, profileResponse.StatusCode);
        var profile = await profileResponse.Content.ReadFromJsonAsync<AccountProfile>(
            cancellationToken: Ct);
        return Assert.IsType<AccountProfile>(profile);
    }

    private sealed record TokenResponse(string AccessToken, long ExpiresIn);

    private sealed record AccountProfile(
        Guid Id,
        string? FullName,
        string? Email,
        string[] Roles);
}
