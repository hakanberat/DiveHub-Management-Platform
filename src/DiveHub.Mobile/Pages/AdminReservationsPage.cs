using DiveHub.Application;
using DiveHub.Domain;
using Microsoft.Maui.Controls.Shapes;

namespace DiveHub.Mobile;

public sealed class AdminDashboardPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly VerticalStackLayout content = new() { Spacing = 18 };
    private readonly Label state = Ui.StateLabel();

    public AdminDashboardPage(DiveHubApiClient api)
    {
        this.api = api; Title = "Dashboard"; Ui.ApplyPage(this);
        Content = new RefreshView
        {
            Command = new Command(async () => await LoadAsync()),
            Content = new ScrollView
            {
                Content = new VerticalStackLayout
                {
                    Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 40), Spacing = 18,
                    Children = { Ui.PageTitle("Operations dashboard"), Ui.Caption("A live overview of reservation workload and outcomes."), state, content }
                }
            }
        };
    }

    protected override async void OnAppearing() { base.OnAppearing(); await LoadAsync(); }

    private async Task LoadAsync()
    {
        state.IsVisible = true; state.TextColor = Theme.Muted; state.Text = "Loading dashboard..."; content.Clear();
        try
        {
            var items = await api.GetAdminReservationsAsync();
            var grid = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
                RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) }, ColumnSpacing = 12, RowSpacing = 12
            };
            grid.Add(Metric("Pending", items.Count(x => x.Status == ReservationStatus.Pending), Theme.Warning), 0, 0);
            grid.Add(Metric("Confirmed", items.Count(x => x.Status == ReservationStatus.Confirmed), Theme.Success), 1, 0);
            grid.Add(Metric("Rejected", items.Count(x => x.Status == ReservationStatus.Rejected), Theme.Danger), 0, 1);
            grid.Add(Metric("Cancelled", items.Count(x => x.Status == ReservationStatus.Cancelled), Theme.Danger), 1, 1);
            content.Add(grid);
            content.Add(Ui.Card(Ui.SectionTitle("Total reservations"), new Label { Text = items.Count.ToString(), FontSize = 32, FontAttributes = FontAttributes.Bold, TextColor = Theme.Turquoise }, Ui.Caption("All reservation records returned by the current API.")));
            var recent = items.OrderByDescending(x => x.CreatedAtUtc).Take(3).ToList();
            if (recent.Count > 0)
            {
                content.Add(Ui.SectionTitle("Recent activity"));
                foreach (var item in recent)
                    content.Add(Ui.Card(Ui.Caption($"Booking #{item.Id}"), Ui.SectionTitle(item.ActivityName), Ui.StatusChip(item.Status), Ui.Body($"{item.ActivityDate:dd MMM yyyy} · {item.ParticipantCount} participants")));
            }
            state.IsVisible = false;
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
    }

    private static View Metric(string label, int count, Color color) => Ui.Card(
        new Label { Text = count.ToString(), FontSize = 30, FontAttributes = FontAttributes.Bold, TextColor = color, HorizontalTextAlignment = TextAlignment.Center },
        new Label { Text = label, FontSize = 13, TextColor = Theme.Muted, HorizontalTextAlignment = TextAlignment.Center });
}

public sealed class AdminReservationsPage : ContentPage, IReservationTarget
{
    private readonly DiveHubApiClient api;
    private readonly CollectionView list = new() { SelectionMode = SelectionMode.Single };
    private readonly HorizontalStackLayout filters = new() { Spacing = 8 };
    private readonly Label state = Ui.StateLabel();
    private List<ReservationDto> reservations = [];
    private List<BoatItem> boats = [];
    private List<InstructorItem> instructors = [];
    private ReservationStatus? filter;

    public AdminReservationsPage(DiveHubApiClient api)
    {
        this.api = api; Title = "Reservations"; Ui.ApplyPage(this);
        AddFilter("All", null); AddFilter("Pending", ReservationStatus.Pending); AddFilter("Confirmed", ReservationStatus.Confirmed);
        AddFilter("Rejected", ReservationStatus.Rejected); AddFilter("Cancelled", ReservationStatus.Cancelled);
        var refresh = Ui.Secondary("Refresh"); refresh.Clicked += async (_, _) => await LoadAsync();
        list.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 14 };
        list.ItemTemplate = ReservationTemplates.SummaryTemplate();
        list.SelectionChanged += async (_, e) =>
        {
            if (e.CurrentSelection.FirstOrDefault() is ReservationDto item)
                await Navigation.PushAsync(new AdminReservationDetailPage(api, item, instructors, boats, LoadAsync));
            list.SelectedItem = null;
        };
        var header = new VerticalStackLayout
        {
            Spacing = 12,
            Children = { Ui.PageTitle("Reservations"), Ui.Caption("Review requests and manage confirmed bookings."), new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = filters }, refresh, state }
        };
        var pageGrid = new Grid
        {
            Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 0),
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }
        };
        pageGrid.Add(header, 0, 0);
        pageGrid.Add(list, 0, 1);
        Content = pageGrid;
    }

    protected override async void OnAppearing() { base.OnAppearing(); await LoadAsync(); }

    public async Task OpenReservationAsync(long? reservationId)
    {
        await LoadAsync();
        if (reservationId is long id && reservations.FirstOrDefault(x => x.Id == id) is { } item)
            await Navigation.PushAsync(new AdminReservationDetailPage(api, item, instructors, boats, LoadAsync));
    }

    private void AddFilter(string text, ReservationStatus? status)
    {
        var button = Ui.Secondary(text); button.MinimumHeightRequest = 40; button.Padding = new Thickness(14, 8);
        button.Clicked += (_, _) => { filter = status; ApplyFilter(); };
        filters.Add(button);
    }

    private async Task LoadAsync()
    {
        state.IsVisible = true; state.TextColor = Theme.Muted; state.Text = "Loading reservations and resources...";
        try
        {
            var reservationTask = api.GetAdminReservationsAsync(); var boatsTask = api.GetBoatsAsync(); var instructorsTask = api.GetInstructorsAsync();
            await Task.WhenAll(reservationTask, boatsTask, instructorsTask);
            reservations = await reservationTask; boats = (await boatsTask).Where(x => x.IsActive).ToList(); instructors = (await instructorsTask).Where(x => x.IsActive).ToList();
            ApplyFilter();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { list.IsVisible = false; state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
    }

    private void ApplyFilter()
    {
        var visible = filter.HasValue ? reservations.Where(x => x.Status == filter.Value).ToList() : reservations;
        list.ItemsSource = visible; list.IsVisible = visible.Count > 0; state.IsVisible = visible.Count == 0;
        state.Text = visible.Count == 0 ? "No reservations match this filter." : "";
    }
}

public sealed class AdminReservationDetailPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly ReservationDto item;
    private readonly List<InstructorItem> instructors;
    private readonly List<BoatItem> boats;
    private readonly Func<Task> refresh;
    private readonly VerticalStackLayout body = new() { Spacing = 18 };

    public AdminReservationDetailPage(DiveHubApiClient api, ReservationDto item, List<InstructorItem> instructors, List<BoatItem> boats, Func<Task> refresh)
    {
        this.api = api; this.item = item; this.instructors = instructors; this.boats = boats; this.refresh = refresh;
        Title = $"Reservation #{item.Id}"; Ui.ApplyPage(this); Render();
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 40), Children = { body } } };
    }

    private void Render()
    {
        body.Add(Ui.PageTitle(item.ActivityName)); body.Add(Ui.StatusChip(item.Status));
        var info = new VerticalStackLayout { Spacing = 9 };
        Add(info, "Customer", item.CustomerFullName ?? item.CustomerEmail); Add(info, "Email", item.ContactEmail); Add(info, "Phone", item.ContactPhone);
        Add(info, "WhatsApp", item.ContactWhatsApp); Add(info, "Date", item.ActivityDate.ToString("dd MMMM yyyy"));
        Add(info, "Participants", item.ParticipantCount.ToString()); Add(info, "Total", $"{item.TotalPrice:0.##} {item.Currency}"); Add(info, "Notes", item.CustomerNotes);
        Add(info, "Instructor", item.InstructorName); Add(info, "Boat", item.BoatName);
        Add(info, "Reason", item.Status == ReservationStatus.Rejected ? item.RejectionReason : item.CancellationReason);
        body.Add(Ui.Card(info));
        if (item.Status == ReservationStatus.Pending) AddPendingActions();
        else if (item.Status == ReservationStatus.Confirmed) AddCancellation();
    }

    private void AddPendingActions()
    {
        var instructor = Ui.Picker("Assign instructor"); instructor.ItemsSource = instructors.Select(x => x.FullName).ToList();
        var boat = Ui.Picker("Assign boat if needed"); boat.ItemsSource = new[] { "No boat" }.Concat(boats.Select(x => $"{x.Name} · capacity {x.Capacity}")).ToList(); boat.SelectedIndex = 0;
        var confirm = Ui.Primary("Confirm reservation");
        confirm.Clicked += async (_, _) =>
        {
            if (instructor.SelectedIndex < 0) { await DisplayAlertAsync("Instructor required", "Select an active instructor.", "OK"); return; }
            await RunAsync(confirm, () => api.ConfirmAsync(item.Id, instructors[instructor.SelectedIndex].Id, boat.SelectedIndex > 0 ? boats[boat.SelectedIndex - 1].Id : null));
        };
        var reject = Ui.Danger("Reject with reason");
        reject.Clicked += async (_, _) =>
        {
            var reason = await DisplayPromptAsync("Reject reservation", "Enter the reason shown to the customer.", "Reject", "Back", maxLength: 1000);
            if (Ui.HasText(reason)) await RunAsync(reject, () => api.RejectAsync(item.Id, reason!.Trim()));
        };
        body.Add(Ui.Card(Ui.SectionTitle("Decision"), Ui.Field("Instructor", instructor), Ui.Field("Boat", boat), confirm, reject));
    }

    private void AddCancellation()
    {
        var cancel = Ui.Danger("Cancel with reason");
        cancel.Clicked += async (_, _) =>
        {
            var reason = await DisplayPromptAsync("Cancel reservation", "Enter the reason shown to the customer.", "Cancel reservation", "Back", maxLength: 1000);
            if (Ui.HasText(reason)) await RunAsync(cancel, () => api.CancelAsync(item.Id, reason!.Trim()));
        };
        body.Add(cancel);
    }

    private async Task RunAsync(Button button, Func<Task> action)
    {
        button.IsEnabled = false;
        try { await action(); await refresh(); await DisplayAlertAsync("Updated", "The reservation was updated.", "Back"); await Navigation.PopAsync(); }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { await DisplayAlertAsync("Operation failed", Ui.Friendly(ex), "OK"); button.IsEnabled = true; }
    }

    private static void Add(VerticalStackLayout target, string label, string? value)
    { if (Ui.HasText(value)) { target.Add(Ui.Caption(label)); target.Add(Ui.Body(value)); } }
}
