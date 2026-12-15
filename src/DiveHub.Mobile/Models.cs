using DiveHub.Application;
using DiveHub.Domain;

namespace DiveHub.Mobile;

public sealed record ApiConfiguration(
    string ApiMode,
    string EmulatorBaseUrl,
    string UsbBaseUrl,
    string ProductionBaseUrl)
{
    public Uri GetBaseUri()
    {
#if !DEBUG
        if (!string.Equals(ApiMode, "Production", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Release builds require ApiMode=Production.");
#endif
        var value = ApiMode.ToLowerInvariant() switch
        {
            "emulator" => EmulatorBaseUrl,
            "usb" => UsbBaseUrl,
            "production" => ProductionBaseUrl,
            _ => throw new InvalidOperationException("Unknown API mode.")
        };

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            throw new InvalidOperationException("The selected API base URL is not configured.");

        if (string.Equals(ApiMode, "Production", StringComparison.OrdinalIgnoreCase) &&
            uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("Production API URL must use HTTPS.");
        }

        return uri;
    }
}

public sealed record AuthTokenResponse(
    string AccessToken,
    long ExpiresIn,
    string? RefreshToken,
    string? TokenType);

public sealed record CurrentUser(
    Guid Id,
    string FullName,
    string Email,
    string[] Roles)
{
    public bool IsAdmin => Roles.Contains("Admin", StringComparer.OrdinalIgnoreCase);
    public bool IsCustomer => Roles.Contains("Customer", StringComparer.OrdinalIgnoreCase);
}

public sealed record BookableActivity(
    int Id,
    string Name,
    string Description,
    ActivityKind Kind,
    decimal Price,
    string Currency,
    int MaxParticipants,
    bool RequiresBoat);

public sealed record ReservationDto(
    long Id,
    Guid CustomerUserId,
    string? CustomerEmail,
    int ActivityId,
    string ActivityName,
    DateOnly ActivityDate,
    int ParticipantCount,
    int? BoatId,
    string? BoatName,
    int? InstructorId,
    string? InstructorName,
    ReservationStatus Status,
    PaymentStatus PaymentStatus,
    decimal UnitPrice,
    decimal TotalPrice,
    string Currency,
    string CustomerNotes,
    DateTime CreatedAtUtc,
    string? CustomerFullName,
    string? ContactEmail,
    string? ContactPhone,
    string? ContactWhatsApp,
    bool ContactByEmail,
    bool ContactByPhone,
    bool ContactByWhatsApp,
    string? RejectionReason,
    string? CancellationReason);

public sealed record NotificationDto(
    long Id,
    long? ReservationId,
    CustomerNotificationKind Kind,
    string Title,
    string Message,
    DateTime CreatedAtUtc,
    DateTime? ReadAtUtc);

public sealed record CreateBookingRequest(
    int ActivityId,
    DateOnly ActivityDate,
    int ParticipantCount,
    string CustomerNotes,
    string CustomerFullName,
    string ContactEmail,
    string ContactPhone,
    string? ContactWhatsApp,
    bool ContactByEmail,
    bool ContactByPhone,
    bool ContactByWhatsApp);

public class ApiException(string message, int statusCode = 0)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class SessionExpiredException()
    : ApiException("Your session expired. Please sign in again.", 401);

