using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DiveHub.Application;
using DiveHub.Domain;
using DiveHub.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DiveHub.Api;

public sealed class PushNotificationOptions
{
    public bool Enabled { get; set; }
    public string? ServiceAccountJsonPath { get; set; }
    public string? ProjectId { get; set; }
}

public sealed class UserNotificationService(DiveHubDbContext db)
    : ICommerceNotificationService
{
    public async Task QueueAsync(
        IEnumerable<Guid> recipientIds,
        long reservationId,
        CustomerNotificationKind kind,
        string title,
        string message,
        CancellationToken ct)
    {
        var recipients = recipientIds.Distinct().ToArray();

        if (recipients.Length == 0)
            return;

        var devices = await db.DeviceRegistrations
            .Where(x => x.IsActive && recipients.Contains(x.UserId))
            .ToListAsync(ct);

        foreach (var recipientId in recipients)
        {
            var notification = new CustomerNotification
            {
                CustomerUserId = recipientId,
                ReservationId = reservationId,
                Kind = kind,
                Title = title,
                Message = message
            };

            db.CustomerNotifications.Add(notification);

            foreach (var device in devices.Where(x => x.UserId == recipientId))
            {
                db.PushDeliveries.Add(new PushDelivery
                {
                    Notification = notification,
                    DeviceRegistration = device,
                    Status = PushDeliveryStatus.Pending,
                    NextAttemptAtUtc = DateTime.UtcNow
                });
            }
        }
    }

    public async Task QueueCommerceAsync(
        Guid recipientId,
        CustomerNotificationKind kind,
        string deduplicationKey,
        string title,
        string message,
        CancellationToken ct)
    {
        if (await db.CustomerNotifications.AnyAsync(
            x => x.DeduplicationKey == deduplicationKey,
            ct))
        {
            return;
        }

        var notification = new CustomerNotification
        {
            CustomerUserId = recipientId,
            Kind = kind,
            DeduplicationKey = deduplicationKey,
            Title = title,
            Message = message
        };

        db.CustomerNotifications.Add(notification);

        var devices = await db.DeviceRegistrations
            .Where(x => x.IsActive && x.UserId == recipientId)
            .ToListAsync(ct);

        var deliveries = new List<PushDelivery>();
        foreach (var device in devices)
        {
            var delivery = new PushDelivery
            {
                Notification = notification,
                DeviceRegistration = device,
                Status = PushDeliveryStatus.Pending,
                NextAttemptAtUtc = DateTime.UtcNow
            };
            deliveries.Add(delivery);
            db.PushDeliveries.Add(delivery);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            foreach (var delivery in deliveries)
                db.Entry(delivery).State = EntityState.Detached;
            db.Entry(notification).State = EntityState.Detached;

            if (await db.CustomerNotifications.AsNoTracking().AnyAsync(
                x => x.DeduplicationKey == deduplicationKey,
                ct))
            {
                return;
            }

            throw;
        }
    }
}

public sealed record FcmSendResult(bool Success, bool InvalidToken, string? Error);

public sealed class FcmSender(
    HttpClient http,
    IOptions<PushNotificationOptions> configured,
    IWebHostEnvironment environment)
{
    private readonly SemaphoreSlim tokenLock = new(1, 1);
    private string? accessToken;
    private DateTime tokenExpiresAtUtc;

    public bool IsEnabled => configured.Value.Enabled;

    public async Task<FcmSendResult> SendAsync(
        DeviceRegistration device,
        CustomerNotification notification,
        CancellationToken ct)
    {
        try
        {
            var account = await ReadAccountAsync(ct);
            var token = await GetAccessTokenAsync(account, ct);
            var projectId = configured.Value.ProjectId?.Trim();

            if (string.IsNullOrWhiteSpace(projectId))
                projectId = account.ProjectId;

            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"https://fcm.googleapis.com/v1/projects/{Uri.EscapeDataString(projectId)}/messages:send");

            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", token);

            request.Content = JsonContent.Create(new
            {
                message = new
                {
                    token = device.Token,
                    notification = new
                    {
                        title = GetPushTitle(notification.Kind),
                        body = GetPushBody(notification.Kind)
                    },
                    data = new Dictionary<string, string>
                    {
                        ["notificationId"] = notification.Id.ToString(),
                        ["reservationId"] = notification.ReservationId?.ToString() ?? "",
                        ["kind"] = notification.Kind.ToString()
                    },
                    android = new
                    {
                        priority = "high",
                        notification = new
                        {
                            channel_id = "reservations",
                            visibility = "private"
                        }
                    }
                }
            });

            using var response = await http.SendAsync(request, ct);

            if (response.IsSuccessStatusCode)
                return new(true, false, null);

            var body = await response.Content.ReadAsStringAsync(ct);
            var invalid = response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone ||
                body.Contains("UNREGISTERED", StringComparison.OrdinalIgnoreCase) ||
                body.Contains("INVALID_ARGUMENT", StringComparison.OrdinalIgnoreCase);

            var error = $"FCM {(int)response.StatusCode}: {Limit(body, 700)}";
            return new(false, invalid, error);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or
            CryptographicException or IOException or InvalidOperationException)
        {
            return new(false, false, Limit(ex.Message, 700));
        }
    }

    private async Task<ServiceAccount> ReadAccountAsync(CancellationToken ct)
    {
        var configuredPath = configured.Value.ServiceAccountJsonPath?.Trim();

        if (string.IsNullOrWhiteSpace(configuredPath))
            throw new InvalidOperationException("FCM service account path is not configured.");

        var path = Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.Combine(environment.ContentRootPath, configuredPath);

        await using var stream = File.OpenRead(path);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = json.RootElement;

        return new ServiceAccount(
            root.GetProperty("project_id").GetString() ?? "",
            root.GetProperty("client_email").GetString() ?? "",
            root.GetProperty("private_key").GetString() ?? "",
            root.TryGetProperty("token_uri", out var tokenUri)
                ? tokenUri.GetString() ?? "https://oauth2.googleapis.com/token"
                : "https://oauth2.googleapis.com/token");
    }

    private async Task<string> GetAccessTokenAsync(
        ServiceAccount account,
        CancellationToken ct)
    {
        if (accessToken is not null && tokenExpiresAtUtc > DateTime.UtcNow.AddMinutes(2))
            return accessToken;

        await tokenLock.WaitAsync(ct);

        try
        {
            if (accessToken is not null && tokenExpiresAtUtc > DateTime.UtcNow.AddMinutes(2))
                return accessToken;

            var now = DateTimeOffset.UtcNow;
            var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new
            {
                alg = "RS256",
                typ = "JWT"
            }));
            var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new
            {
                iss = account.ClientEmail,
                scope = "https://www.googleapis.com/auth/firebase.messaging",
                aud = account.TokenUri,
                iat = now.ToUnixTimeSeconds(),
                exp = now.AddMinutes(55).ToUnixTimeSeconds()
            }));
            var unsigned = $"{header}.{payload}";

            using var rsa = RSA.Create();
            rsa.ImportFromPem(account.PrivateKey);
            var signature = rsa.SignData(
                Encoding.ASCII.GetBytes(unsigned),
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);

            using var request = new HttpRequestMessage(HttpMethod.Post, account.TokenUri)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                    ["assertion"] = $"{unsigned}.{Base64Url(signature)}"
                })
            };

            using var response = await http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));

            accessToken = json.RootElement.GetProperty("access_token").GetString()
                ?? throw new InvalidOperationException("Google OAuth response has no access token.");
            var expiresIn = json.RootElement.GetProperty("expires_in").GetInt32();
            tokenExpiresAtUtc = DateTime.UtcNow.AddSeconds(expiresIn);
            return accessToken;
        }
        finally
        {
            tokenLock.Release();
        }
    }

    private static string GetPushTitle(CustomerNotificationKind kind) => kind switch
    {
        CustomerNotificationKind.ReservationRequested => "New reservation request",
        CustomerNotificationKind.ReservationConfirmed => "Reservation confirmed",
        CustomerNotificationKind.ReservationRejected => "Reservation request rejected",
        CustomerNotificationKind.ReservationCancelled => "Reservation cancelled",
        CustomerNotificationKind.OrderCreated => "Order received",
        CustomerNotificationKind.OrderStatusChanged => "Order updated",
        CustomerNotificationKind.PaymentStatusChanged => "Payment updated",
        CustomerNotificationKind.SupportReply => "Support replied",
        _ => "Dive Hub"
    };

    private static string GetPushBody(CustomerNotificationKind kind) => kind switch
    {
        CustomerNotificationKind.ReservationRequested => "There is a new reservation request.",
        CustomerNotificationKind.ReservationConfirmed => "Your reservation has been confirmed.",
        CustomerNotificationKind.ReservationRejected => "Your reservation request was rejected.",
        CustomerNotificationKind.ReservationCancelled => "Your reservation was cancelled.",
        CustomerNotificationKind.OrderCreated => "Your order has been received.",
        CustomerNotificationKind.OrderStatusChanged => "Your order status changed.",
        CustomerNotificationKind.PaymentStatusChanged => "Your payment status changed.",
        CustomerNotificationKind.SupportReply => "There is a new reply to your support request.",
        _ => "You have a new notification."
    };

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Limit(string value, int max) =>
        value.Length <= max ? value : value[..max];

    private sealed record ServiceAccount(
        string ProjectId,
        string ClientEmail,
        string PrivateKey,
        string TokenUri);
}

public sealed class PushDeliveryWorker(
    IServiceScopeFactory scopes,
    FcmSender sender,
    ILogger<PushDeliveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!sender.IsEnabled)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                continue;
            }

            var processed = await ProcessNextAsync(stoppingToken);
            if (!processed)
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }

    private async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DiveHubDbContext>();
        var now = DateTime.UtcNow;

        var candidateId = await db.PushDeliveries
            .Where(x =>
                (x.Status == PushDeliveryStatus.Pending ||
                 (x.Status == PushDeliveryStatus.Processing && x.LockedUntilUtc < now)) &&
                x.NextAttemptAtUtc <= now)
            .OrderBy(x => x.NextAttemptAtUtc)
            .Select(x => x.Id)
            .FirstOrDefaultAsync(ct);

        if (candidateId == 0)
            return false;

        var claimed = await db.PushDeliveries
            .Where(x => x.Id == candidateId &&
                (x.Status == PushDeliveryStatus.Pending ||
                 (x.Status == PushDeliveryStatus.Processing && x.LockedUntilUtc < now)))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.Status, PushDeliveryStatus.Processing)
                .SetProperty(x => x.LockedUntilUtc, now.AddMinutes(2)), ct);

        if (claimed == 0)
            return true;

        var delivery = await db.PushDeliveries
            .Include(x => x.Notification)
            .Include(x => x.DeviceRegistration)
            .SingleAsync(x => x.Id == candidateId, ct);

        if (!delivery.DeviceRegistration.IsActive ||
            delivery.DeviceRegistration.UserId != delivery.Notification.CustomerUserId)
        {
            delivery.Status = PushDeliveryStatus.Failed;
            delivery.LastError = "Device is inactive or belongs to another account.";
            delivery.LockedUntilUtc = null;
            await db.SaveChangesAsync(ct);
            return true;
        }

        var result = await sender.SendAsync(
            delivery.DeviceRegistration,
            delivery.Notification,
            ct);

        delivery.AttemptCount++;
        delivery.LockedUntilUtc = null;

        if (result.Success)
        {
            delivery.Status = PushDeliveryStatus.Sent;
            delivery.SentAtUtc = DateTime.UtcNow;
            delivery.LastError = null;
        }
        else if (result.InvalidToken || delivery.AttemptCount >= 8)
        {
            delivery.Status = PushDeliveryStatus.Failed;
            delivery.LastError = result.Error;

            if (result.InvalidToken)
                delivery.DeviceRegistration.IsActive = false;
        }
        else
        {
            delivery.Status = PushDeliveryStatus.Pending;
            delivery.LastError = result.Error;
            delivery.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(
                Math.Min(900, 10 * Math.Pow(2, delivery.AttemptCount - 1)));
        }

        await db.SaveChangesAsync(ct);

        if (!result.Success)
            logger.LogWarning("FCM delivery {DeliveryId} failed: {Error}", delivery.Id, result.Error);

        return true;
    }
}
