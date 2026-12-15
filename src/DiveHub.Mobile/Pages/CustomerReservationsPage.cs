using System.Globalization;
using DiveHub.Domain;
using Microsoft.Maui.Controls.Shapes;

namespace DiveHub.Mobile;

public sealed class GuestBookingsPage : ContentPage
{
    public GuestBookingsPage(SessionService session, DiveHubApiClient api, PushRegistrationService push)
    {
        Title = "Bookings";
        Ui.ApplyPage(this);
        var signIn = Ui.Primary("Sign in to book");
        signIn.Clicked += async (_, _) => await Navigation.PushAsync(new SignInPage(session, api, push));
        var register = Ui.Secondary("Create an account");
        register.Clicked += async (_, _) => await Navigation.PushAsync(new RegisterPage(session, api, push));
        Content = new VerticalStackLayout
        {
            Padding = new Thickness(Ui.PagePadding), VerticalOptions = LayoutOptions.Center, Spacing = 14,
            Children = { Ui.State("◇", "Your dive plans in one place", "Sign in to request a reservation and follow every status update."), signIn, register }
        };
    }
}

public sealed class CustomerReservationsPage : ContentPage, IReservationTarget, IBookingTarget
{
    private readonly SessionService session;
    private readonly DiveHubApiClient api;
    private readonly CollectionView list = new() { SelectionMode = SelectionMode.Single };
    private readonly Label state = Ui.StateLabel();
    private List<ReservationDto> reservations = [];
    private bool loaded;

    public CustomerReservationsPage(SessionService session, DiveHubApiClient api)
    {
        this.session = session;
        this.api = api;
        Title = "Bookings";
        Ui.ApplyPage(this);
        var add = Ui.Primary("New booking");
        add.Clicked += async (_, _) => await Navigation.PushAsync(new NewBookingPage(session, api));
        var refresh = Ui.Secondary("Refresh");
        refresh.Clicked += async (_, _) => await LoadAsync();
        list.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 14 };
        list.ItemTemplate = ReservationTemplates.SummaryTemplate();
        list.SelectionChanged += async (_, e) =>
        {
            if (e.CurrentSelection.FirstOrDefault() is ReservationDto item)
                await Navigation.PushAsync(new CustomerReservationDetailPage(item));
            list.SelectedItem = null;
        };
        var header = new VerticalStackLayout
        {
            Spacing = 12,
            Children = { Ui.PageTitle("My bookings"), Ui.Caption("Track requests, confirmations and important updates."), add, refresh, state }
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

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!loaded) await LoadAsync();
    }

    public async Task OpenReservationAsync(long? reservationId)
    {
        await LoadAsync();
        if (reservationId is long id && reservations.FirstOrDefault(x => x.Id == id) is { } item)
            await Navigation.PushAsync(new CustomerReservationDetailPage(item));
    }

    public Task StartBookingAsync(int activityId) => Navigation.PushAsync(new NewBookingPage(session, api, activityId));

    private async Task LoadAsync()
    {
        state.IsVisible = true; state.TextColor = Theme.Muted; state.Text = "Loading bookings...";
        try
        {
            reservations = await api.GetMyReservationsAsync();
            list.ItemsSource = reservations;
            list.IsVisible = reservations.Count > 0;
            state.Text = reservations.Count == 0 ? "No bookings yet. Explore an activity to start planning." : "";
            state.IsVisible = reservations.Count == 0;
            loaded = true;
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            list.IsVisible = false; state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex);
        }
    }
}

public sealed class NewBookingPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly int? initialActivityId;
    private readonly Picker activity = Ui.Picker("Select an activity or course");
    private readonly DatePicker date = Ui.DatePicker(DateTime.Today.AddDays(2), DateTime.Today.AddDays(2));
    private readonly Stepper participants = new() { Minimum = 1, Maximum = 100, Value = 1, Increment = 1 };
    private readonly Label participantText = Ui.Body("1 participant");
    private readonly Entry fullName = Ui.Entry("Full name");
    private readonly Entry email = Ui.Entry("Contact email", Keyboard.Email);
    private readonly Entry phone = Ui.Entry("Mobile phone", Keyboard.Telephone);
    private readonly Entry whatsapp = Ui.Entry("WhatsApp (optional)", Keyboard.Telephone);
    private readonly Editor notes = Ui.Editor("Notes (optional)");
    private readonly CheckBox byEmail = new() { IsChecked = true, Color = Theme.Turquoise };
    private readonly CheckBox byPhone = new() { IsChecked = true, Color = Theme.Turquoise };
    private readonly CheckBox byWhatsApp = new() { Color = Theme.Turquoise };
    private readonly Label state = Ui.StateLabel();
    private readonly Button submit = Ui.Primary("Send booking request");
    private List<BookableActivity> activities = [];

    public NewBookingPage(SessionService session, DiveHubApiClient api, int? initialActivityId = null)
    {
        this.api = api; this.initialActivityId = initialActivityId;
        Title = "New booking"; Ui.ApplyPage(this);
        fullName.Text = session.User?.FullName; email.Text = session.User?.Email;
        participants.ValueChanged += (_, e) => participantText.Text = $"{(int)e.NewValue} participant{((int)e.NewValue == 1 ? "" : "s")}";
        submit.Clicked += async (_, _) => await SubmitAsync();
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 40), Spacing = 18,
                Children =
                {
                    Ui.PageTitle("Plan your experience"),
                    Ui.Caption("Choose an activity and share the contact details the dive center should use."),
                    Ui.Card(
                        Ui.Field("Activity or course", activity),
                        Ui.Field("Preferred date", date, "Bookings require at least two days' notice."),
                        Ui.Field("Participants", new VerticalStackLayout { Spacing = 4, Children = { participantText, participants } }),
                        Ui.Field("Full name", fullName), Ui.Field("Contact email", email), Ui.Field("Phone", phone), Ui.Field("WhatsApp", whatsapp),
                        Ui.SectionTitle("Contact preferences"), ContactRow("Email", byEmail), ContactRow("Phone", byPhone), ContactRow("WhatsApp", byWhatsApp),
                        Ui.Field("Notes", notes), state, submit)
                }
            }
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (activities.Count == 0) await LoadActivitiesAsync();
    }

    private async Task LoadActivitiesAsync()
    {
        state.Text = "Loading activities..."; state.IsVisible = true;
        try
        {
            activities = await api.GetActivitiesAsync();
            activity.ItemsSource = activities.Select(x => $"{x.Name} · {x.Price:0.##} {x.Currency}").ToList();
            var index = initialActivityId is int id ? activities.FindIndex(x => x.Id == id) : 0;
            activity.SelectedIndex = index >= 0 ? index : activities.Count > 0 ? 0 : -1;
            state.IsVisible = activities.Count == 0;
            state.Text = activities.Count == 0 ? "No bookable activities are available." : "";
            submit.IsEnabled = activities.Count > 0;
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); submit.IsEnabled = false;
        }
    }

    private async Task SubmitAsync()
    {
        if (activity.SelectedIndex < 0 || activity.SelectedIndex >= activities.Count || string.IsNullOrWhiteSpace(fullName.Text) ||
            string.IsNullOrWhiteSpace(email.Text) || string.IsNullOrWhiteSpace(phone.Text) || (!byEmail.IsChecked && !byPhone.IsChecked && !byWhatsApp.IsChecked))
        {
            state.IsVisible = true; state.TextColor = Theme.Danger;
            state.Text = "Select an activity, complete the required contact details and choose a contact method.";
            return;
        }
        submit.IsEnabled = false; state.TextColor = Theme.Muted; state.Text = "Sending request..."; state.IsVisible = true;
        try
        {
            var selected = activities[activity.SelectedIndex];
            await api.CreateReservationAsync(new CreateBookingRequest(
                selected.Id, DateOnly.FromDateTime(date.Date ?? DateTime.Today.AddDays(2)), (int)participants.Value, notes.Text ?? "",
                fullName.Text.Trim(), email.Text.Trim(), phone.Text.Trim(), string.IsNullOrWhiteSpace(whatsapp.Text) ? null : whatsapp.Text.Trim(),
                byEmail.IsChecked, byPhone.IsChecked, byWhatsApp.IsChecked));
            await DisplayAlertAsync("Request sent", "Dive Hub received your booking request.", "View bookings");
            await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
        finally { submit.IsEnabled = true; }
    }

    private static HorizontalStackLayout ContactRow(string label, CheckBox box) => new()
    { Spacing = 8, Children = { box, new Label { Text = label, TextColor = Theme.Text, VerticalTextAlignment = TextAlignment.Center } } };
}

public sealed class CustomerReservationDetailPage : ContentPage
{
    public CustomerReservationDetailPage(ReservationDto item)
    {
        Title = $"Booking #{item.Id}"; Ui.ApplyPage(this);
        var details = new VerticalStackLayout { Spacing = 10 };
        Add(details, "Date", item.ActivityDate.ToString("d MMMM yyyy", CultureInfo.CurrentCulture));
        Add(details, "Participants", item.ParticipantCount.ToString(CultureInfo.CurrentCulture));
        Add(details, "Total", $"{item.TotalPrice:0.##} {item.Currency}"); Add(details, "Payment", item.PaymentStatus.ToString());
        Add(details, "Instructor", item.InstructorName); Add(details, "Boat", item.BoatName); Add(details, "Notes", item.CustomerNotes);
        Add(details, "Status reason", item.Status == ReservationStatus.Rejected ? item.RejectionReason : item.CancellationReason);
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 40), Spacing = 18,
                Children = { Ui.PageTitle(item.ActivityName), Ui.StatusChip(item.Status), Ui.Card(details) }
            }
        };
    }

    private static void Add(VerticalStackLayout target, string label, string? value)
    {
        if (!Ui.HasText(value)) return;
        target.Add(Ui.Caption(label)); target.Add(Ui.Body(value));
    }
}

internal static class ReservationTemplates
{
    public static DataTemplate SummaryTemplate() => new(() =>
    {
        var title = Ui.SectionTitle(""); title.SetBinding(Label.TextProperty, nameof(ReservationDto.ActivityName));
        var id = Ui.Caption(""); id.SetBinding(Label.TextProperty, new Binding(nameof(ReservationDto.Id), stringFormat: "Booking #{0}"));
        var status = new Label { FontAttributes = FontAttributes.Bold, FontSize = 12 };
        status.SetBinding(Label.TextProperty, nameof(ReservationDto.Status));
        status.SetBinding(Label.TextColorProperty, new Binding(nameof(ReservationDto.Status), converter: new ReservationStatusForegroundConverter()));
        var statusChip = new Border
        {
            StrokeThickness = 0, Padding = new Thickness(11, 5), HorizontalOptions = LayoutOptions.Start,
            StrokeShape = new RoundRectangle { CornerRadius = 99 }, Content = status
        };
        statusChip.SetBinding(VisualElement.BackgroundColorProperty, new Binding(nameof(ReservationDto.Status), converter: new ReservationStatusBackgroundConverter()));
        var date = Ui.Body(""); date.SetBinding(Label.TextProperty, new Binding(nameof(ReservationDto.ActivityDate), stringFormat: "{0:dd MMM yyyy}"));
        var total = Ui.Body(""); total.SetBinding(Label.TextProperty, new Binding(nameof(ReservationDto.TotalPrice), stringFormat: "{0:0.##}"));
        var currency = Ui.Caption(""); currency.SetBinding(Label.TextProperty, nameof(ReservationDto.Currency));
        return new Border
        {
            BackgroundColor = Theme.Surface, Stroke = Theme.Outline, StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = Ui.CardRadius }, Padding = 18,
            Content = new VerticalStackLayout
            { Spacing = 8, Children = { id, title, statusChip, new HorizontalStackLayout { Spacing = 6, Children = { date, Ui.Caption("·"), total, currency } } } }
        };
    });
}
