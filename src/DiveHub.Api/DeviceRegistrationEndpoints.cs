using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using DiveHub.Application;
using DiveHub.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;

namespace DiveHub.Api;

public static class DeviceRegistrationEndpoints
{
    public static IEndpointRouteBuilder MapDeviceRegistrationEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/devices")
            .RequireAuthorization();

        group.MapPut("/current", RegisterAsync);
        group.MapDelete("/current", UnregisterAsync);
        return app;
    }

    private static async Task<IResult> RegisterAsync(
        RegisterDeviceRequest request,
        HttpContext context,
        DiveHubDbContext db,
        CancellationToken ct)
    {
        if (!TryGetUserId(context.User, out var userId))
            return Results.Unauthorized();

        var installationId = request.InstallationId?.Trim() ?? "";
        var token = request.Token?.Trim() ?? "";
        var platform = request.Platform?.Trim() ?? "";

        if (installationId.Length is < 16 or > 100 ||
            token.Length is < 20 or > 4096 ||
            !string.Equals(platform, "Android", StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new { error = "Invalid device registration." });
        }

        var tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(token));

        // A refreshed FCM token can only belong to one installation.
        await db.DeviceRegistrations
            .Where(x => x.TokenHash == tokenHash &&
                x.InstallationId != installationId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.IsActive, false)
                .SetProperty(x => x.UpdatedAtUtc, DateTime.UtcNow), ct);

        var device = await db.DeviceRegistrations
            .SingleOrDefaultAsync(x => x.InstallationId == installationId, ct);

        if (device is null)
        {
            device = new DiveHub.Domain.DeviceRegistration
            {
                UserId = userId,
                InstallationId = installationId,
                Token = token,
                TokenHash = tokenHash,
                Platform = "Android"
            };
            db.DeviceRegistrations.Add(device);
        }
        else
        {
            // Reassigning the installation is intentional on account change.
            // Pending deliveries still verify the notification owner before send.
            device.UserId = userId;
            device.Token = token;
            device.TokenHash = tokenHash;
            device.Platform = "Android";
            device.IsActive = true;
            device.UpdatedAtUtc = DateTime.UtcNow;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Results.Conflict(new { error = "Device registration changed. Retry." });
        }

        return Results.NoContent();
    }

    private static async Task<IResult> UnregisterAsync(
        [FromBody] UnregisterDeviceRequest request,
        HttpContext context,
        DiveHubDbContext db,
        CancellationToken ct)
    {
        if (!TryGetUserId(context.User, out var userId))
            return Results.Unauthorized();

        var installationId = request.InstallationId?.Trim() ?? "";

        if (installationId.Length is < 16 or > 100)
            return Results.BadRequest(new { error = "Invalid installation identifier." });

        await db.DeviceRegistrations
            .Where(x => x.InstallationId == installationId && x.UserId == userId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.IsActive, false)
                .SetProperty(x => x.UpdatedAtUtc, DateTime.UtcNow), ct);

        return Results.NoContent();
    }

    private static bool TryGetUserId(ClaimsPrincipal principal, out Guid userId)
    {
        var id = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal.FindFirstValue("sub");
        return Guid.TryParse(id, out userId);
    }
}
