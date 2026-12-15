using Microsoft.Extensions.DependencyInjection;

namespace DiveHub.Mobile;

public sealed class App : Microsoft.Maui.Controls.Application
{
    private Window? window;

    public App()
    {
        UserAppTheme = AppTheme.Unspecified;
        RequestedThemeChanged += (_, _) => _ = ResetAsync();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        window = new Window(new ContentPage
        {
            BackgroundColor = Theme.Navy,
            Content = new VerticalStackLayout
            {
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Center,
                Spacing = 18,
                Padding = 32,
                Children =
                {
                    new Image { Source = "divehub_logo.png", HeightRequest = 104, Aspect = Aspect.AspectFit },
                    new ActivityIndicator { IsRunning = true, Color = Theme.Aqua },
                    new Label
                    {
                        Text = "Preparing your next dive…",
                        TextColor = Colors.White,
                        FontSize = 15,
                        HorizontalTextAlignment = TextAlignment.Center
                    }
                }
            }
        });

        _ = InitializeAsync();
        return window;
    }

    public static async Task ResetAsync()
    {
        if (Current is App app)
            await app.InitializeAsync();
    }

    public static async Task OpenReservationsAsync(long? reservationId = null)
    {
        if (Current?.Windows.FirstOrDefault()?.Page is AppTabs tabs)
        {
            await tabs.OpenReservationsAsync(reservationId);
            return;
        }

        await ResetAsync();
        if (Current?.Windows.FirstOrDefault()?.Page is AppTabs refreshed)
            await refreshed.OpenReservationsAsync(reservationId);
    }

    public static async Task OpenBookingAsync(int activityId)
    {
        if (Current?.Windows.FirstOrDefault()?.Page is AppTabs tabs)
            await tabs.OpenBookingAsync(activityId);
    }

    private async Task InitializeAsync()
    {
        var session = MauiProgram.Services.GetRequiredService<SessionService>();
        var api = MauiProgram.Services.GetRequiredService<DiveHubApiClient>();

        try
        {
            if (await session.GetTokenAsync() is not null)
            {
                session.SetUser(await api.GetMeAsync());
                _ = MauiProgram.Services.GetRequiredService<PushRegistrationService>().RegisterPendingAsync();
            }
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            if (ex is SessionExpiredException)
                await session.ClearAsync();
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            var page = new AppTabs(
                session,
                api,
                MauiProgram.Services.GetRequiredService<PushRegistrationService>());

            if (window is not null)
                window.Page = page;
            else if (Windows.FirstOrDefault() is { } currentWindow)
                currentWindow.Page = page;
        });

        NotificationNavigation.TryOpenPending();
    }
}

public sealed class AppTabs : TabbedPage
{
    private readonly NavigationPage? reservationsTab;
    private readonly IReservationTarget? reservationTarget;
    private readonly IBookingTarget? bookingTarget;

    public AppTabs(SessionService session, DiveHubApiClient api, PushRegistrationService push)
    {
        Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific.TabbedPage.SetToolbarPlacement(
            this,
            Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific.ToolbarPlacement.Bottom);
        BarBackgroundColor = Theme.IsDark ? Theme.DarkSurface : Colors.White;
        BarTextColor = Theme.Muted;
        SelectedTabColor = Theme.Turquoise;
        UnselectedTabColor = Theme.Muted;

        if (session.User?.IsAdmin == true)
        {
            Children.Add(Wrap(new AdminDashboardPage(api), "Dashboard", "◆"));

            var reservations = new AdminReservationsPage(api);
            reservationTarget = reservations;
            reservationsTab = Wrap(reservations, "Reservations", "▤");
            Children.Add(reservationsTab);

            Children.Add(Wrap(new ActivityManagementPage(api), "Management", "▦"));
            Children.Add(Wrap(new AdminCommercePage(api), "Commerce", "◇"));
            Children.Add(Wrap(new ProfilePage(session, api, push), "Profile", "●"));
        }
        else
        {
            Children.Add(Wrap(new HomePage(api, session), "Home", "⌂"));
            Children.Add(Wrap(new ExplorePage(api, session), "Explore", "⌕"));
            Children.Add(Wrap(new StorePage(api, session), "Store", "◇"));

            if (session.User is null)
            {
                Children.Add(Wrap(new GuestBookingsPage(session, api, push), "Bookings", "▤"));
                Children.Add(Wrap(new ProfilePage(session, api, push), "Profile", "●"));
            }
            else
            {
                var bookings = new CustomerReservationsPage(session, api);
                bookingTarget = bookings;
                reservationTarget = bookings;
                reservationsTab = Wrap(bookings, "Bookings", "▤");
                Children.Add(reservationsTab);
                Children.Add(Wrap(new CustomerMorePage(session, api, push), "More", "☰"));
            }
        }
    }

    public async Task OpenReservationsAsync(long? reservationId)
    {
        if (reservationsTab is null || reservationTarget is null)
            return;

        CurrentPage = reservationsTab;
        await reservationTarget.OpenReservationAsync(reservationId);
    }

    public async Task OpenBookingAsync(int activityId)
    {
        if (reservationsTab is null || bookingTarget is null)
            return;

        CurrentPage = reservationsTab;
        await bookingTarget.StartBookingAsync(activityId);
    }

    private static NavigationPage Wrap(Page page, string title, string glyph)
    {
        page.Title = title;
        return new NavigationPage(page)
        {
            Title = title,
            IconImageSource = new FontImageSource
            {
                Glyph = glyph,
                Size = 20,
                Color = Theme.Turquoise
            },
            BarBackgroundColor = Theme.Navy,
            BarTextColor = Colors.White
        };
    }
}

public interface IReservationTarget
{
    Task OpenReservationAsync(long? reservationId);
}

public interface IBookingTarget
{
    Task StartBookingAsync(int activityId);
}

public static class NotificationNavigation
{
    public static long? PendingReservationId { get; set; }

    public static void TryOpenPending()
    {
        if (PendingReservationId is not long id)
            return;

        MainThread.BeginInvokeOnMainThread(async () =>
        {
            var session = MauiProgram.Services.GetRequiredService<SessionService>();
            if (session.User is null)
                return;

            PendingReservationId = null;
            await App.OpenReservationsAsync(id);
        });
    }
}
