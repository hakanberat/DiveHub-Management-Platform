namespace DiveHub.Domain;

public enum CustomerNotificationKind
{
    ReservationConfirmed = 1,
    ReservationRejected = 2,
    ReservationRequested = 3,
    ReservationCancelled = 4,
    OrderCreated = 10,
    OrderStatusChanged = 11,
    PaymentStatusChanged = 12,
    SupportReply = 13
}

public sealed class DeviceRegistration
{
    public long Id { get; set; }
    public Guid UserId { get; set; }
    public string InstallationId { get; set; } = "";
    public string Token { get; set; } = "";
    public byte[] TokenHash { get; set; } = [];
    public string Platform { get; set; } = "Android";
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public enum PushDeliveryStatus
{
    Pending = 0,
    Processing = 1,
    Sent = 2,
    Failed = 3
}

public sealed class PushDelivery
{
    public long Id { get; set; }
    public long NotificationId { get; set; }
    public CustomerNotification Notification { get; set; } = null!;
    public long DeviceRegistrationId { get; set; }
    public DeviceRegistration DeviceRegistration { get; set; } = null!;
    public PushDeliveryStatus Status { get; set; }
    public int AttemptCount { get; set; }
    public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LockedUntilUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
    public string? LastError { get; set; }
}

public sealed class CustomerNotification
{
    public long Id { get; set; }

    public Guid CustomerUserId { get; set; }

    public long? ReservationId { get; set; }

    public string? DeduplicationKey { get; set; }

    public CustomerNotificationKind Kind { get; set; }

    public string Title { get; set; } = "";

    public string Message { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }
        = DateTime.UtcNow;

    public DateTime? ReadAtUtc { get; set; }
}
