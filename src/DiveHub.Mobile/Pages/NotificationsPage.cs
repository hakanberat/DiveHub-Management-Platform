namespace DiveHub.Mobile;

using Microsoft.Maui.Controls.Shapes;

public sealed class NotificationsPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly CollectionView list = new() { SelectionMode = SelectionMode.Single };
    private readonly Label state = Ui.StateLabel();

    public NotificationsPage(DiveHubApiClient api)
    {
        this.api = api;
        Title = "Notifications";
        Ui.ApplyPage(this);
        var refresh = Ui.Secondary("Refresh");
        refresh.Clicked += async (_, _) => await LoadAsync();
        list.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 14 };
        list.ItemTemplate = new DataTemplate(() =>
        {
            var title = Ui.SectionTitle(""); title.SetBinding(Label.TextProperty, nameof(NotificationDto.Title));
            var message = Ui.Body(""); message.SetBinding(Label.TextProperty, nameof(NotificationDto.Message));
            var date = Ui.Caption(""); date.SetBinding(Label.TextProperty, new Binding(nameof(NotificationDto.CreatedAtUtc), stringFormat: "{0:g} UTC"));
            var unread = Ui.Caption(""); unread.Text = "Tap to open and mark as read";
            return new Border
            {
                BackgroundColor = Theme.Surface, Stroke = Theme.Outline, StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = Ui.CardRadius }, Padding = 18,
                Content = new VerticalStackLayout { Spacing = 8, Children = { title, message, date, unread } }
            };
        });
        list.SelectionChanged += async (_, e) =>
        {
            if (e.CurrentSelection.FirstOrDefault() is not NotificationDto item) return;
            list.SelectedItem = null;
            try
            {
                if (item.ReadAtUtc is null) await api.MarkNotificationReadAsync(item.Id);
                if (item.ReservationId is long id) await App.OpenReservationsAsync(id);
                else await DisplayAlertAsync(item.Title, item.Message, "Close");
            }
            catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
            { await DisplayAlertAsync("Could not open notification", Ui.Friendly(ex), "OK"); }
        };

        var header = new VerticalStackLayout
        { Spacing = 12, Children = { Ui.PageTitle("Notifications"), Ui.Caption("Booking decisions and important Dive Hub updates."), refresh, state } };
        var pageGrid = new Grid
        {
            Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 0),
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }
        };
        pageGrid.Add(header, 0, 0);
        pageGrid.Add(list, 0, 1);
        Content = pageGrid;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        state.IsVisible = true; state.TextColor = Theme.Muted; state.Text = "Loading notifications...";
        try
        {
            var items = await api.GetNotificationsAsync();
            list.ItemsSource = items; list.IsVisible = items.Count > 0;
            state.IsVisible = items.Count == 0;
            state.Text = items.Count == 0 ? "You're all caught up. New booking updates will appear here." : "";
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { list.IsVisible = false; state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
    }
}
