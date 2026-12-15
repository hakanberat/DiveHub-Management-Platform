using System.Globalization;
using DiveHub.Application;

namespace DiveHub.Mobile;

public sealed class DiveLogbookPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly SearchBar search = new()
    {
        Placeholder = "Search site, buddy or notes",
        MinimumHeightRequest = 52
    };
    private readonly CollectionView list = new()
    {
        SelectionMode = SelectionMode.Single,
        ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 12 }
    };
    private readonly Label state = Ui.StateLabel();
    private readonly Label total = Ui.SectionTitle("0");
    private readonly Label time = Ui.SectionTitle("0h 0m");
    private readonly Label depth = Ui.SectionTitle("0.0 m");

    public DiveLogbookPage(DiveHubApiClient api)
    {
        this.api = api;
        Title = "Logbook";
        Ui.ApplyPage(this);

        var add = Ui.Primary("Log a dive");
        add.Clicked += async (_, _) => await Navigation.PushAsync(new DiveLogEntryFormPage(api));
        search.SearchButtonPressed += async (_, _) => await LoadAsync();
        search.TextChanged += async (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.NewTextValue))
                await LoadAsync();
        };
        list.ItemTemplate = EntryTemplate();
        list.SelectionChanged += async (_, e) =>
        {
            if (e.CurrentSelection.FirstOrDefault() is DiveLogEntryDto entry)
                await Navigation.PushAsync(new DiveLogEntryDetailPage(api, entry));
            list.SelectedItem = null;
        };

        var stats = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 8
        };
        stats.Add(Stat("Dives", total), 0, 0);
        stats.Add(Stat("Underwater", time), 1, 0);
        stats.Add(Stat("Max depth", depth), 2, 0);

        var grid = new Grid
        {
            Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 0),
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star)
            },
            RowSpacing = 14
        };
        grid.Add(Ui.PageTitle("Dive Logbook"), 0, 0);
        grid.Add(Ui.Caption("Completed dives, private to your Dive Hub account."), 0, 1);
        grid.Add(stats, 0, 2);
        var actions = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 10
        };
        actions.Add(search, 0, 0);
        actions.Add(add, 1, 0);
        grid.Add(actions, 0, 3);
        var content = new Grid();
        content.Add(list);
        content.Add(state);
        grid.Add(content, 0, 4);
        Content = grid;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        state.Text = "Loading your logbook…";
        state.IsVisible = true;
        list.IsVisible = false;
        try
        {
            var entriesTask = api.GetDiveLogEntriesAsync(search.Text);
            var statsTask = api.GetDiveLogbookStatsAsync();
            await Task.WhenAll(entriesTask, statsTask);
            var entries = await entriesTask;
            var stats = await statsTask;
            list.ItemsSource = entries;
            total.Text = stats.TotalDives.ToString(CultureInfo.InvariantCulture);
            time.Text = $"{stats.TotalBottomTimeMinutes / 60}h {stats.TotalBottomTimeMinutes % 60}m";
            depth.Text = $"{stats.MaxDepthMeters:0.0} m";
            list.IsVisible = entries.Count > 0;
            state.Text = entries.Count == 0 ? "No matching dives. Log your first completed dive." : "";
            state.IsVisible = entries.Count == 0;
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            state.Text = Ui.Friendly(ex);
        }
    }

    private static View Stat(string label, Label value) => Ui.Card(value, Ui.Caption(label));

    private static DataTemplate EntryTemplate() => new(() =>
    {
        var number = Ui.Caption("");
        number.SetBinding(Label.TextProperty, new Binding(nameof(DiveLogEntryDto.DiveNumber), stringFormat: "Dive #{0}"));
        var site = Ui.SectionTitle("");
        site.SetBinding(Label.TextProperty, nameof(DiveLogEntryDto.DiveSite));
        var date = Ui.Caption("");
        date.SetBinding(Label.TextProperty, new Binding(nameof(DiveLogEntryDto.DiveDate), stringFormat: "{0:dd MMM yyyy}"));
        var metrics = Ui.Body("");
        metrics.SetBinding(Label.TextProperty, new MultiBinding
        {
            StringFormat = "{0:0.0} m · {1} min",
            Bindings =
            {
                new Binding(nameof(DiveLogEntryDto.MaxDepthMeters)),
                new Binding(nameof(DiveLogEntryDto.BottomTimeMinutes))
            }
        });
        return Ui.Card(number, site, date, metrics);
    });
}

public sealed class DiveLogEntryDetailPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private DiveLogEntryDto entry;
    private readonly VerticalStackLayout body = new() { Spacing = 14 };

    public DiveLogEntryDetailPage(DiveHubApiClient api, DiveLogEntryDto entry)
    {
        this.api = api;
        this.entry = entry;
        Title = $"Dive #{entry.DiveNumber}";
        Ui.ApplyPage(this);
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 36),
                Spacing = 16,
                Children = { body }
            }
        };
        Render();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            entry = await api.GetDiveLogEntryAsync(entry.Id);
            Render();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            await DisplayAlertAsync("Could not refresh", Ui.Friendly(ex), "OK");
        }
    }

    private void Render()
    {
        body.Clear();
        body.Add(Ui.Caption($"DIVE #{entry.DiveNumber}"));
        body.Add(Ui.PageTitle(entry.DiveSite));
        body.Add(Ui.Body($"{entry.DiveDate:dd MMM yyyy}" + (Ui.HasText(entry.Location) ? $" · {entry.Location}" : "")));

        var details = new VerticalStackLayout { Spacing = 10 };
        Add(details, "Maximum depth", $"{entry.MaxDepthMeters:0.0} m");
        Add(details, "Bottom time", $"{entry.BottomTimeMinutes} min");
        Add(details, "Entry / exit", Times(entry.EntryTime, entry.ExitTime));
        Add(details, "Surface interval", entry.SurfaceIntervalMinutes.HasValue ? $"{entry.SurfaceIntervalMinutes} min" : null);
        Add(details, "Water / visibility", Measurements(entry.WaterTemperatureCelsius, entry.VisibilityMeters));
        Add(details, "Gas", entry.GasMixture);
        Add(details, "Cylinder pressure", Pressures(entry.CylinderStartPressureBar, entry.CylinderEndPressureBar));
        Add(details, "Exposure suit", string.Join(" · ", new[] { entry.SuitType, entry.SuitLength, entry.SuitThicknessMm.HasValue ? $"{entry.SuitThicknessMm:0.0} mm" : null }.Where(Ui.HasText)));
        Add(details, "Weight", entry.WeightKg.HasValue ? $"{entry.WeightKg:0.0} kg" : null);
        Add(details, "Buddy", entry.DiveBuddy);
        Add(details, "Instructor", entry.DiveInstructor);
        body.Add(Ui.Card(details));
        AddSection("Equipment", entry.EquipmentConfiguration);
        AddSection("Conditions", entry.DiveConditions);
        AddSection("Personal notes", entry.Notes);

        var edit = Ui.Primary("Edit dive");
        edit.Clicked += async (_, _) => await Navigation.PushAsync(new DiveLogEntryFormPage(api, entry));
        var delete = Ui.Danger("Delete dive");
        delete.Clicked += async (_, _) => await DeleteAsync(delete);
        body.Add(edit);
        body.Add(delete);
    }

    private async Task DeleteAsync(Button button)
    {
        if (!await DisplayAlertAsync("Delete dive", "Delete this personal dive record? This cannot be undone.", "Delete", "Keep"))
            return;
        button.IsEnabled = false;
        try
        {
            await api.DeleteDiveLogEntryAsync(entry.Id, entry.RowVersion);
            await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            button.IsEnabled = true;
            await DisplayAlertAsync("Delete failed", Ui.Friendly(ex), "OK");
        }
    }

    private void AddSection(string title, string? value)
    {
        if (Ui.HasText(value))
            body.Add(Ui.Card(Ui.SectionTitle(title), Ui.Body(value)));
    }

    private static void Add(VerticalStackLayout target, string label, string? value)
    {
        if (!Ui.HasText(value))
            return;
        target.Add(Ui.Caption(label));
        target.Add(Ui.Body(value));
    }

    private static string? Times(TimeOnly? entry, TimeOnly? exit) =>
        entry.HasValue || exit.HasValue ? $"{entry?.ToString("HH:mm") ?? "—"} / {exit?.ToString("HH:mm") ?? "—"}" : null;
    private static string? Measurements(decimal? water, decimal? visibility) =>
        water.HasValue || visibility.HasValue ? $"{(water.HasValue ? $"{water:0.0} °C" : "—")} · {(visibility.HasValue ? $"{visibility:0.0} m" : "—")}" : null;
    private static string? Pressures(int? start, int? end) =>
        start.HasValue || end.HasValue ? $"{start?.ToString() ?? "—"} / {end?.ToString() ?? "—"} bar" : null;
}

public sealed class DiveLogEntryFormPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly DiveLogEntryDto? existing;
    private readonly Entry number = Numeric("Dive number");
    private readonly DatePicker date = Ui.DatePicker(new DateTime(1950, 1, 1), DateTime.Today);
    private readonly Entry site = Ui.Entry("Dive site");
    private readonly Entry location = Ui.Entry("Location");
    private readonly Entry maxDepth = Numeric("Maximum depth in meters");
    private readonly Entry bottomTime = Numeric("Bottom time in minutes");
    private readonly Entry entryTime = Ui.Entry("HH:mm");
    private readonly Entry exitTime = Ui.Entry("HH:mm");
    private readonly Entry surfaceInterval = Numeric("Surface interval in minutes");
    private readonly Entry waterTemperature = Numeric("Water temperature °C");
    private readonly Entry visibility = Numeric("Visibility in meters");
    private readonly Entry gas = Ui.Entry("Gas mixture, e.g. Air or EAN32");
    private readonly Entry startPressure = Numeric("Starting pressure bar");
    private readonly Entry endPressure = Numeric("Ending pressure bar");
    private readonly Entry suitType = Ui.Entry("Suit type");
    private readonly Entry suitLength = Ui.Entry("Suit length");
    private readonly Entry suitThickness = Numeric("Suit thickness mm");
    private readonly Entry weight = Numeric("Weight kg");
    private readonly Entry buddy = Ui.Entry("Dive buddy");
    private readonly Entry instructor = Ui.Entry("Dive instructor");
    private readonly Editor equipment = Ui.Editor("Equipment configuration");
    private readonly Editor conditions = Ui.Editor("Dive conditions");
    private readonly Editor notes = Ui.Editor("Personal notes");
    private readonly Label state = Ui.StateLabel();
    private readonly Button save = Ui.Primary("Save dive");

    public DiveLogEntryFormPage(DiveHubApiClient api, DiveLogEntryDto? existing = null)
    {
        this.api = api;
        this.existing = existing;
        Title = existing is null ? "Log a dive" : "Edit dive";
        Ui.ApplyPage(this);
        date.MaximumDate = DateTime.Today;
        save.Clicked += async (_, _) => await SaveAsync();
        Populate();

        var form = new VerticalStackLayout
        {
            Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 42),
            Spacing = 14,
            Children =
            {
                Ui.PageTitle(existing is null ? "Log a Dive" : "Edit Dive"),
                Ui.Caption("Completed dives are separate from reservations and private to your account."),
                Ui.Card(
                    Ui.SectionTitle("Dive details"),
                    Ui.Field("Dive number", number), Ui.Field("Dive date", date),
                    Ui.Field("Dive site", site), Ui.Field("Location", location),
                    Ui.Field("Maximum depth", maxDepth), Ui.Field("Bottom time", bottomTime),
                    Ui.Field("Entry time", entryTime, "Optional, 24-hour HH:mm"),
                    Ui.Field("Exit time", exitTime, "Optional, 24-hour HH:mm"),
                    Ui.Field("Surface interval", surfaceInterval),
                    Ui.Field("Water temperature", waterTemperature), Ui.Field("Visibility", visibility),
                    Ui.Field("Gas mixture", gas), Ui.Field("Starting cylinder pressure", startPressure),
                    Ui.Field("Ending cylinder pressure", endPressure)),
                Ui.Card(
                    Ui.SectionTitle("Equipment and people"),
                    Ui.Field("Suit type", suitType), Ui.Field("Suit length", suitLength),
                    Ui.Field("Suit thickness", suitThickness), Ui.Field("Weight", weight),
                    Ui.Field("Dive buddy", buddy), Ui.Field("Dive instructor", instructor),
                    Ui.Field("Equipment configuration", equipment),
                    Ui.Field("Dive conditions", conditions), Ui.Field("Personal notes", notes)),
                state,
                save
            }
        };
        Content = new ScrollView { Content = form };
    }

    private async Task SaveAsync()
    {
        state.IsVisible = true;
        state.TextColor = Theme.Danger;
        if (!int.TryParse(number.Text, out var diveNumber) || diveNumber <= 0 ||
            string.IsNullOrWhiteSpace(site.Text) ||
            !TryDecimal(maxDepth.Text, out var depthValue) || depthValue is < 0 or > 400 ||
            !int.TryParse(bottomTime.Text, out var minutes) || minutes is < 1 or > 1440 ||
            !TryOptionalTime(entryTime.Text, out var entered) || !TryOptionalTime(exitTime.Text, out var exited))
        {
            state.Text = "Enter a valid dive number, date, site, depth, bottom time and optional HH:mm times.";
            return;
        }

        var request = new SaveDiveLogEntryRequest(
            diveNumber,
            DateOnly.FromDateTime(date.Date ?? DateTime.Today),
            site.Text.Trim(),
            Clean(location.Text),
            entered,
            exited,
            depthValue,
            minutes,
            OptionalInt(surfaceInterval.Text),
            OptionalDecimal(waterTemperature.Text),
            OptionalDecimal(visibility.Text),
            Clean(gas.Text),
            OptionalInt(startPressure.Text),
            OptionalInt(endPressure.Text),
            Clean(suitType.Text),
            Clean(suitLength.Text),
            OptionalDecimal(suitThickness.Text),
            OptionalDecimal(weight.Text),
            Clean(equipment.Text),
            Clean(buddy.Text),
            Clean(instructor.Text),
            Clean(conditions.Text),
            Clean(notes.Text),
            existing?.RowVersion);

        save.IsEnabled = false;
        state.TextColor = Theme.Muted;
        state.Text = "Saving dive…";
        try
        {
            if (existing is null)
                await api.CreateDiveLogEntryAsync(request);
            else
                await api.UpdateDiveLogEntryAsync(existing.Id, request);
            await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            state.TextColor = Theme.Danger;
            state.Text = Ui.Friendly(ex);
        }
        finally
        {
            save.IsEnabled = true;
        }
    }

    private void Populate()
    {
        if (existing is null)
            return;
        number.Text = existing.DiveNumber.ToString(CultureInfo.InvariantCulture);
        date.Date = existing.DiveDate.ToDateTime(TimeOnly.MinValue);
        site.Text = existing.DiveSite;
        location.Text = existing.Location;
        maxDepth.Text = LocalizedDecimal.Format(existing.MaxDepthMeters, CultureInfo.CurrentCulture);
        bottomTime.Text = Convert.ToString(existing.BottomTimeMinutes, CultureInfo.CurrentCulture);
        entryTime.Text = existing.EntryTime?.ToString("HH:mm");
        exitTime.Text = existing.ExitTime?.ToString("HH:mm");
        surfaceInterval.Text = Convert.ToString(existing.SurfaceIntervalMinutes, CultureInfo.CurrentCulture);
        waterTemperature.Text = LocalizedDecimal.Format(existing.WaterTemperatureCelsius, CultureInfo.CurrentCulture);
        visibility.Text = LocalizedDecimal.Format(existing.VisibilityMeters, CultureInfo.CurrentCulture);
        gas.Text = existing.GasMixture;
        startPressure.Text = Convert.ToString(existing.CylinderStartPressureBar, CultureInfo.CurrentCulture);
        endPressure.Text = Convert.ToString(existing.CylinderEndPressureBar, CultureInfo.CurrentCulture);
        suitType.Text = existing.SuitType;
        suitLength.Text = existing.SuitLength;
        suitThickness.Text = LocalizedDecimal.Format(existing.SuitThicknessMm, CultureInfo.CurrentCulture);
        weight.Text = LocalizedDecimal.Format(existing.WeightKg, CultureInfo.CurrentCulture);
        equipment.Text = existing.EquipmentConfiguration;
        buddy.Text = existing.DiveBuddy;
        instructor.Text = existing.DiveInstructor;
        conditions.Text = existing.DiveConditions;
        notes.Text = existing.Notes;
    }

    private static Entry Numeric(string placeholder) => Ui.Entry(placeholder, Keyboard.Numeric);
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static int? OptionalInt(string? value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out var result) ? result : null;
    private static decimal? OptionalDecimal(string? value) => TryDecimal(value, out var result) ? result : null;
    private static bool TryDecimal(string? value, out decimal result) =>
        LocalizedDecimal.TryParse(value, CultureInfo.CurrentCulture, out result);
    private static bool TryOptionalTime(string? value, out TimeOnly? result)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            result = null;
            return true;
        }
        if (TimeOnly.TryParseExact(value.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            result = parsed;
            return true;
        }
        result = null;
        return false;
    }
}

public sealed class CustomerMorePage : ContentPage
{
    public CustomerMorePage(SessionService session, DiveHubApiClient api, PushRegistrationService push)
    {
        Title = "More";
        Ui.ApplyPage(this);
        var logbook = Ui.Primary("Dive Logbook");
        logbook.Clicked += async (_, _) => await Navigation.PushAsync(new DiveLogbookPage(api));
        var profile = Ui.Secondary("Profile and sign out");
        profile.Clicked += async (_, _) => await Navigation.PushAsync(new ProfilePage(session, api, push));
        var notifications = Ui.Secondary("Notifications");
        notifications.Clicked += async (_, _) => await Navigation.PushAsync(new NotificationsPage(api));

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 36),
                Spacing = 14,
                Children =
                {
                    Ui.PageTitle("More"),
                    Ui.Caption("Your personal diving records, notifications and account."),
                    Ui.Card(Ui.SectionTitle("Personal diving"), Ui.Body("Log completed dives independently from bookings."), logbook),
                    Ui.Card(Ui.SectionTitle("Account"), notifications, profile)
                }
            }
        };
    }
}
