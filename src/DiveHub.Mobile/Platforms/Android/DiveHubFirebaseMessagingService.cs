#if FIREBASE_MESSAGING
using Android.App;
using Android.Content;
using AndroidX.Core.App;
using Firebase.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace DiveHub.Mobile;

[Service(Exported = false)]
[IntentFilter(["com.google.firebase.MESSAGING_EVENT"])]
public sealed class DiveHubFirebaseMessagingService : FirebaseMessagingService
{
    public override void OnNewToken(string token)
    {
        base.OnNewToken(token);
        _ = MauiProgram.Services
            .GetRequiredService<PushRegistrationService>()
            .RegisterTokenAsync(token);
    }

    public override void OnMessageReceived(RemoteMessage message)
    {
        base.OnMessageReceived(message);

        message.Data.TryGetValue("reservationId", out var reservationId);
        var intent = new Intent(this, typeof(MainActivity));
        intent.PutExtra("reservationId", reservationId);
        intent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);

        var pending = PendingIntent.GetActivity(
            this,
            (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() & int.MaxValue),
            intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var title = message.GetNotification()?.Title ?? "Dive Hub";
        var body = message.GetNotification()?.Body ?? "You have a new notification.";
        var notification = new NotificationCompat.Builder(this, "reservations")
            .SetContentTitle(title)
            .SetContentText(body)
            .SetSmallIcon(Android.Resource.Drawable.IcDialogInfo)
            .SetAutoCancel(true)
            .SetVisibility((int)NotificationVisibility.Private)
            .SetContentIntent(pending)
            .Build();

        NotificationManagerCompat.From(this).Notify(
            (int)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() & int.MaxValue),
            notification);
    }
}
#endif
