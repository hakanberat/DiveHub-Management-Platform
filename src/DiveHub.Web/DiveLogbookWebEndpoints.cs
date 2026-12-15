using System.Globalization;
using System.Net;
using DiveHub.Application;
using DiveHub.Web.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;

namespace DiveHub.Web;

public static class DiveLogbookWebEndpoints
{
    private const string WebScheme = "DiveHubWeb";

    public static IEndpointRouteBuilder MapDiveLogbookWebEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/logbook")
            .RequireAuthorization("CustomerOnly");
        group.MapPost("/create", CreateAsync);
        group.MapPost("/{id:long}/update", UpdateAsync);
        group.MapPost("/{id:long}/delete", DeleteAsync);
        return app;
    }

    private static async Task<IResult> CreateAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        DiveLogbookApiClient api,
        CancellationToken ct)
    {
        if (!await antiforgery.IsRequestValidAsync(context))
            return Results.BadRequest("Invalid security token.");
        var parsed = await ParseAsync(context, null, ct);
        if (parsed is null)
            return Results.Redirect("/logbook/new?status=invalid");
        var token = await context.GetTokenAsync(WebScheme, "access_token");
        if (string.IsNullOrWhiteSpace(token))
            return Results.Redirect("/customer/login?error=expired");

        var status = await api.CreateAsync(token, parsed, ct);
        return Results.Redirect(status switch
        {
            HttpStatusCode.Created => "/logbook?status=created",
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "/customer/login?error=expired",
            HttpStatusCode.Conflict => "/logbook/new?status=duplicate",
            _ => "/logbook/new?status=invalid"
        });
    }

    private static async Task<IResult> UpdateAsync(
        long id,
        HttpContext context,
        IAntiforgery antiforgery,
        DiveLogbookApiClient api,
        CancellationToken ct)
    {
        if (!await antiforgery.IsRequestValidAsync(context))
            return Results.BadRequest("Invalid security token.");
        var form = await context.Request.ReadFormAsync(ct);
        if (!TryBase64(form["RowVersion"], out var rowVersion))
            return Results.Redirect($"/logbook/{id}/edit?status=conflict");
        var parsed = Parse(form, rowVersion);
        if (parsed is null)
            return Results.Redirect($"/logbook/{id}/edit?status=invalid");
        var token = await context.GetTokenAsync(WebScheme, "access_token");
        if (string.IsNullOrWhiteSpace(token))
            return Results.Redirect("/customer/login?error=expired");

        var status = await api.UpdateAsync(token, id, parsed, ct);
        return Results.Redirect(status switch
        {
            HttpStatusCode.OK => "/logbook?status=updated",
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "/customer/login?error=expired",
            HttpStatusCode.Conflict => $"/logbook/{id}/edit?status=conflict",
            HttpStatusCode.NotFound => "/logbook?status=missing",
            _ => $"/logbook/{id}/edit?status=invalid"
        });
    }

    private static async Task<IResult> DeleteAsync(
        long id,
        HttpContext context,
        IAntiforgery antiforgery,
        DiveLogbookApiClient api,
        CancellationToken ct)
    {
        if (!await antiforgery.IsRequestValidAsync(context))
            return Results.BadRequest("Invalid security token.");
        var form = await context.Request.ReadFormAsync(ct);
        if (!TryBase64(form["RowVersion"], out var rowVersion))
            return Results.Redirect("/logbook?status=conflict");
        var token = await context.GetTokenAsync(WebScheme, "access_token");
        if (string.IsNullOrWhiteSpace(token))
            return Results.Redirect("/customer/login?error=expired");

        var status = await api.DeleteAsync(token, id, rowVersion, ct);
        return Results.Redirect(status switch
        {
            HttpStatusCode.NoContent => "/logbook?status=deleted",
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "/customer/login?error=expired",
            HttpStatusCode.Conflict => "/logbook?status=conflict",
            _ => "/logbook?status=missing"
        });
    }

    private static async Task<SaveDiveLogEntryRequest?> ParseAsync(
        HttpContext context,
        byte[]? rowVersion,
        CancellationToken ct) =>
        Parse(await context.Request.ReadFormAsync(ct), rowVersion);

    private static SaveDiveLogEntryRequest? Parse(IFormCollection form, byte[]? rowVersion)
    {
        if (!int.TryParse(form["DiveNumber"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ||
            !DateOnly.TryParseExact(form["DiveDate"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
            !decimal.TryParse(form["MaxDepthMeters"], NumberStyles.Number, CultureInfo.InvariantCulture, out var depth) ||
            !int.TryParse(form["BottomTimeMinutes"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var bottomTime))
            return null;

        return new SaveDiveLogEntryRequest(
            number,
            date,
            form["DiveSite"].ToString(),
            Clean(form["Location"]),
            Time(form["EntryTime"]),
            Time(form["ExitTime"]),
            depth,
            bottomTime,
            Int(form["SurfaceIntervalMinutes"]),
            Decimal(form["WaterTemperatureCelsius"]),
            Decimal(form["VisibilityMeters"]),
            Clean(form["GasMixture"]),
            Int(form["CylinderStartPressureBar"]),
            Int(form["CylinderEndPressureBar"]),
            Clean(form["SuitType"]),
            Clean(form["SuitLength"]),
            Decimal(form["SuitThicknessMm"]),
            Decimal(form["WeightKg"]),
            Clean(form["EquipmentConfiguration"]),
            Clean(form["DiveBuddy"]),
            Clean(form["DiveInstructor"]),
            Clean(form["DiveConditions"]),
            Clean(form["Notes"]),
            rowVersion);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static int? Int(string? value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : null;
    private static decimal? Decimal(string? value) => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var result) ? result : null;
    private static TimeOnly? Time(string? value) => TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var result) ? result : null;

    private static bool TryBase64(string? value, out byte[] bytes)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            bytes = [];
            return false;
        }

        try
        {
            bytes = Convert.FromBase64String(value);
            return bytes.Length > 0;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }
}
