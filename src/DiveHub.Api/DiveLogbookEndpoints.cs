using System.Security.Claims;
using DiveHub.Application;
using DiveHub.Domain;
using DiveHub.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;

namespace DiveHub.Api;

public static class DiveLogbookEndpoints
{
    public static IEndpointRouteBuilder MapDiveLogbookEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/customer/logbook")
            .RequireAuthorization("CustomerOnly");

        group.MapGet("", ListAsync);
        group.MapGet("/stats", StatsAsync);
        group.MapGet("/{id:long}", GetAsync);
        group.MapPost("", CreateAsync);
        group.MapPut("/{id:long}", UpdateAsync);
        group.MapDelete("/{id:long}", DeleteAsync);

        return app;
    }

    private static async Task<IResult> ListAsync(
        ClaimsPrincipal principal,
        DiveHubDbContext db,
        string? search = null,
        DateOnly? from = null,
        DateOnly? to = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        if (!TryGetUserId(principal, out var userId))
            return Results.Unauthorized();
        if (page < 1 || pageSize is < 1 or > 100 ||
            search?.Length > 100 || from > to)
        {
            return Results.BadRequest(new { error = "Invalid logbook query." });
        }

        var query = db.DiveLogEntries.AsNoTracking()
            .Where(x => x.UserId == userId);

        if (from.HasValue)
            query = query.Where(x => x.DiveDate >= from.Value);
        if (to.HasValue)
            query = query.Where(x => x.DiveDate <= to.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x =>
                x.DiveSite.Contains(term) ||
                (x.Location != null && x.Location.Contains(term)) ||
                (x.DiveBuddy != null && x.DiveBuddy.Contains(term)) ||
                (x.DiveInstructor != null && x.DiveInstructor.Contains(term)) ||
                (x.Notes != null && x.Notes.Contains(term)));
        }

        var entities = await query
            .OrderByDescending(x => x.DiveDate)
            .ThenByDescending(x => x.DiveNumber)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Results.Ok(entities.Select(ToDto).ToList());
    }

    private static async Task<IResult> StatsAsync(
        ClaimsPrincipal principal,
        DiveHubDbContext db,
        CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId))
            return Results.Unauthorized();

        var query = db.DiveLogEntries.AsNoTracking()
            .Where(x => x.UserId == userId);
        var total = await query.CountAsync(ct);
        if (total == 0)
            return Results.Ok(new DiveLogbookStats(0, 0, 0, null, null));

        var bottomTime = await query.SumAsync(x => x.BottomTimeMinutes, ct);
        var maxDepth = await query.MaxAsync(x => x.MaxDepthMeters, ct);
        var last = await query.OrderByDescending(x => x.DiveDate)
            .ThenByDescending(x => x.DiveNumber)
            .Select(x => new { x.DiveDate, x.DiveSite })
            .FirstAsync(ct);

        return Results.Ok(new DiveLogbookStats(
            total,
            bottomTime,
            maxDepth,
            last.DiveDate,
            last.DiveSite));
    }

    private static async Task<IResult> GetAsync(
        long id,
        ClaimsPrincipal principal,
        DiveHubDbContext db,
        CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId))
            return Results.Unauthorized();

        var entry = await db.DiveLogEntries.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
        return entry is null ? Results.NotFound() : Results.Ok(ToDto(entry));
    }

    private static async Task<IResult> CreateAsync(
        SaveDiveLogEntryRequest request,
        ClaimsPrincipal principal,
        DiveHubDbContext db,
        CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId))
            return Results.Unauthorized();
        var errors = Validate(request, requireRowVersion: false);
        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        var entry = new DiveLogEntry
        {
            UserId = userId,
            CreatedAtUtc = DateTime.UtcNow
        };
        Apply(entry, request);
        db.DiveLogEntries.Add(entry);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Results.Conflict(new { error = "Dive number already exists or the entry violates a database constraint." });
        }

        return Results.Created($"/api/customer/logbook/{entry.Id}", ToDto(entry));
    }

    private static async Task<IResult> UpdateAsync(
        long id,
        SaveDiveLogEntryRequest request,
        ClaimsPrincipal principal,
        DiveHubDbContext db,
        CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId))
            return Results.Unauthorized();
        var errors = Validate(request, requireRowVersion: true);
        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        var entry = await db.DiveLogEntries
            .SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
        if (entry is null)
            return Results.NotFound();

        db.Entry(entry).Property(x => x.RowVersion).OriginalValue = request.RowVersion!;
        Apply(entry, request);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Conflict(new { error = "The dive entry was changed by another session." });
        }
        catch (DbUpdateException)
        {
            return Results.Conflict(new { error = "Dive number already exists or the entry violates a database constraint." });
        }

        return Results.Ok(ToDto(entry));
    }

    private static async Task<IResult> DeleteAsync(
        long id,
        [FromBody] DeleteDiveLogEntryRequest request,
        ClaimsPrincipal principal,
        DiveHubDbContext db,
        CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId))
            return Results.Unauthorized();
        if (request.RowVersion is not { Length: > 0 })
            return Results.BadRequest(new { error = "Row version is required." });

        var entry = await db.DiveLogEntries
            .SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
        if (entry is null)
            return Results.NotFound();

        db.Entry(entry).Property(x => x.RowVersion).OriginalValue = request.RowVersion;
        db.DiveLogEntries.Remove(entry);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Conflict(new { error = "The dive entry was changed by another session." });
        }

        return Results.NoContent();
    }

    private static Dictionary<string, string[]> Validate(
        SaveDiveLogEntryRequest request,
        bool requireRowVersion)
    {
        var errors = new Dictionary<string, string[]>();
        static bool TooLong(string? value, int length) => value?.Trim().Length > length;

        if (request.DiveNumber <= 0)
            errors[nameof(request.DiveNumber)] = ["Dive number must be positive."];
        if (request.DiveDate == default ||
            request.DiveDate > DateOnly.FromDateTime(DateTime.UtcNow))
            errors[nameof(request.DiveDate)] = ["Dive date must not be in the future."];
        if (string.IsNullOrWhiteSpace(request.DiveSite) || TooLong(request.DiveSite, 200))
            errors[nameof(request.DiveSite)] = ["Dive site is required and must be at most 200 characters."];
        if (request.MaxDepthMeters is < 0 or > 400)
            errors[nameof(request.MaxDepthMeters)] = ["Maximum depth must be between 0 and 400 meters."];
        if (request.BottomTimeMinutes is < 1 or > 1440)
            errors[nameof(request.BottomTimeMinutes)] = ["Bottom time must be between 1 and 1440 minutes."];
        if (request.SurfaceIntervalMinutes is < 0 or > 10080)
            errors[nameof(request.SurfaceIntervalMinutes)] = ["Surface interval is out of range."];
        if (request.WaterTemperatureCelsius is < -5 or > 60)
            errors[nameof(request.WaterTemperatureCelsius)] = ["Water temperature is out of range."];
        if (request.VisibilityMeters is < 0 or > 1000)
            errors[nameof(request.VisibilityMeters)] = ["Visibility is out of range."];
        if (request.CylinderStartPressureBar is < 0 or > 500 ||
            request.CylinderEndPressureBar is < 0 or > 500 ||
            request.CylinderStartPressureBar.HasValue && request.CylinderEndPressureBar > request.CylinderStartPressureBar)
            errors["CylinderPressure"] = ["Cylinder pressure values are invalid."];
        if (request.SuitThicknessMm is < 0 or > 30 || request.WeightKg is < 0 or > 300)
            errors["Equipment"] = ["Suit thickness or weight is out of range."];
        if (TooLong(request.Location, 200) || TooLong(request.GasMixture, 80) ||
            TooLong(request.SuitType, 80) || TooLong(request.SuitLength, 80) ||
            TooLong(request.EquipmentConfiguration, 2000) || TooLong(request.DiveBuddy, 200) ||
            TooLong(request.DiveInstructor, 200) || TooLong(request.DiveConditions, 1000) ||
            TooLong(request.Notes, 4000))
            errors["TextFields"] = ["One or more text fields exceed their maximum length."];
        if (requireRowVersion && request.RowVersion is not { Length: > 0 })
            errors[nameof(request.RowVersion)] = ["Row version is required."];

        return errors;
    }

    private static void Apply(DiveLogEntry entry, SaveDiveLogEntryRequest request)
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        entry.DiveNumber = request.DiveNumber;
        entry.DiveDate = request.DiveDate;
        entry.DiveSite = request.DiveSite.Trim();
        entry.Location = Clean(request.Location);
        entry.EntryTime = request.EntryTime;
        entry.ExitTime = request.ExitTime;
        entry.MaxDepthMeters = request.MaxDepthMeters;
        entry.BottomTimeMinutes = request.BottomTimeMinutes;
        entry.SurfaceIntervalMinutes = request.SurfaceIntervalMinutes;
        entry.WaterTemperatureCelsius = request.WaterTemperatureCelsius;
        entry.VisibilityMeters = request.VisibilityMeters;
        entry.GasMixture = Clean(request.GasMixture);
        entry.CylinderStartPressureBar = request.CylinderStartPressureBar;
        entry.CylinderEndPressureBar = request.CylinderEndPressureBar;
        entry.SuitType = Clean(request.SuitType);
        entry.SuitLength = Clean(request.SuitLength);
        entry.SuitThicknessMm = request.SuitThicknessMm;
        entry.WeightKg = request.WeightKg;
        entry.EquipmentConfiguration = Clean(request.EquipmentConfiguration);
        entry.DiveBuddy = Clean(request.DiveBuddy);
        entry.DiveInstructor = Clean(request.DiveInstructor);
        entry.DiveConditions = Clean(request.DiveConditions);
        entry.Notes = Clean(request.Notes);
        entry.UpdatedAtUtc = DateTime.UtcNow;
    }

    private static DiveLogEntryDto ToDto(DiveLogEntry x) => new(
        x.Id, x.DiveNumber, x.DiveDate, x.DiveSite, x.Location,
        x.EntryTime, x.ExitTime, x.MaxDepthMeters, x.BottomTimeMinutes,
        x.SurfaceIntervalMinutes, x.WaterTemperatureCelsius, x.VisibilityMeters,
        x.GasMixture, x.CylinderStartPressureBar, x.CylinderEndPressureBar,
        x.SuitType, x.SuitLength, x.SuitThicknessMm, x.WeightKg,
        x.EquipmentConfiguration, x.DiveBuddy, x.DiveInstructor,
        x.DiveConditions, x.Notes, x.CreatedAtUtc, x.UpdatedAtUtc, x.RowVersion);

    private static bool TryGetUserId(ClaimsPrincipal principal, out Guid userId) =>
        Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
}
