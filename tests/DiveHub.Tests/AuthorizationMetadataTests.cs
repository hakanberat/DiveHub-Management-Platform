using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Net;

namespace DiveHub.Tests;

public sealed class AuthorizationMetadataTests
{
    [Theory]
    [InlineData("/api/admin/reservations/{id:long}/cancel", "AdminOnly")]
    [InlineData("/api/admin/reservations/{id:long}/confirm", "AdminOnly")]
    [InlineData("/api/admin/catalog/activities/{id:int}", "AdminOnly")]
    [InlineData("/api/reservations/mine", "CustomerOnly")]
    [InlineData("/api/customer/commerce/checkout", "CustomerOnly")]
    [InlineData("/api/customer/commerce/orders/{orderId:guid}/cancel", "CustomerOnly")]
    [InlineData("/api/admin/commerce/orders/{orderId:guid}/status", "AdminOnly")]
    [InlineData("/api/admin/commerce/inventory/{variantId:int}/adjust", "AdminOnly")]
    [InlineData("/api/admin/commerce/payments/{paymentId:guid}/verify", "AdminOnly")]
    [InlineData("/api/admin/reservations/pending-count", "AdminOnly")]
    [InlineData("/api/admin/reservations/occupied-resources", "AdminOnly")]
    [InlineData("/api/customer/commerce/support/{threadId:guid}/messages", "CustomerOnly")]
    [InlineData("/api/customer/logbook/{id:long}", "CustomerOnly")]
    [InlineData("/api/customer/logbook/stats", "CustomerOnly")]
    public void Sensitive_routes_require_expected_policy(string route, string policy)
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.AddLogging(logging => logging.ClearProviders());
                    services.AddDataProtection().UseEphemeralDataProtectionProvider();
                });
                builder.ConfigureAppConfiguration(
                    (_, configuration) => configuration.AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:DiveHub"] = "Server=(localdb)\\mssqllocaldb;Database=DiveHubMetadataOnly;Trusted_Connection=True"
                        }));
            });
        _ = factory.CreateClient();

        var endpoints = factory.Services
            .GetServices<EndpointDataSource>()
            .SelectMany(x => x.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(x => x.RoutePattern.RawText == route)
            .ToArray();

        Assert.NotEmpty(endpoints);
        Assert.All(endpoints, endpoint =>
        {
            var authorization = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.Contains(authorization, item => item.Policy == policy);
        });
    }

    [Theory]
    [InlineData("/api/customer/notifications/")]
    [InlineData("/api/customer/notifications/{id:long}/read")]
    [InlineData("/api/devices/current")]
    public void User_scoped_routes_require_authentication(string route)
    {
        using var factory = CreateFactory();
        _ = factory.CreateClient();

        var endpoints = factory.Services
            .GetServices<EndpointDataSource>()
            .SelectMany(x => x.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(x => x.RoutePattern.RawText == route)
            .ToArray();

        Assert.NotEmpty(endpoints);
        Assert.All(endpoints, endpoint =>
            Assert.NotEmpty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()));
    }

    [Fact]
    public async Task Api_responses_include_security_headers()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            "/health",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Contains("default-src 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public void Normal_runtime_does_not_map_test_payment_confirmation()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.AddLogging(logging => logging.ClearProviders());
                    services.AddDataProtection().UseEphemeralDataProtectionProvider();
                });
                builder.ConfigureAppConfiguration(
                    (_, configuration) => configuration.AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:DiveHub"] = "Server=(localdb)\\mssqllocaldb;Database=DiveHubMetadataOnly;Trusted_Connection=True",
                            ["Commerce:EnableIsolatedTestPayments"] = "true"
                        }));
            });
        _ = factory.CreateClient();

        var routes = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(x => x.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(x => x.RoutePattern.RawText)
            .ToArray();

        Assert.DoesNotContain(
            "/api/customer/commerce/payments/{paymentId:guid}/test-confirm",
            routes);
    }

    private static WebApplicationFactory<Program> CreateFactory()
    {
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.AddLogging(logging => logging.ClearProviders());
                    services.AddDataProtection().UseEphemeralDataProtectionProvider();
                });
                builder.ConfigureAppConfiguration(
                    (_, configuration) => configuration.AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:DiveHub"] = "Server=(localdb)\\mssqllocaldb;Database=DiveHubMetadataOnly;Trusted_Connection=True"
                        }));
            });
    }
}
