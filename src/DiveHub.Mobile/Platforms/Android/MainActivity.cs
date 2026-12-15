using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace DiveHub.Mobile;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize |
        ConfigChanges.Orientation |
        ConfigChanges.UiMode |
        ConfigChanges.ScreenLayout |
        ConfigChanges.SmallestScreenSize |
        ConfigChanges.Density)]
public sealed class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        CreateNotificationChannel();
        CaptureReservation(Intent);

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu &&
            CheckSelfPermission("android.permission.POST_NOTIFICATIONS") != Permission.Granted)
        {
            RequestPermissions(["android.permission.POST_NOTIFICATIONS"], 1001);
        }
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Intent = intent;
        CaptureReservation(intent);
        NotificationNavigation.TryOpenPending();
    }

    private static void CaptureReservation(Intent? intent)
    {
        if (long.TryParse(intent?.GetStringExtra("reservationId"), out var id))
            NotificationNavigation.PendingReservationId = id;
    }

    private void CreateNotificationChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            return;

        var manager = (NotificationManager)GetSystemService(NotificationService)!;
        var channel = new NotificationChannel(
            "reservations",
            "Reservation updates",
            NotificationImportance.High)
        {
            Description = "Dive Hub reservation requests and status updates",
            LockscreenVisibility = NotificationVisibility.Private
        };
        manager.CreateNotificationChannel(channel);
    }
}
