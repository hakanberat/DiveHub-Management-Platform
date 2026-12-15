using System.Globalization;
using DiveHub.Application;
using DiveHub.Domain;

namespace DiveHub.Mobile;

public sealed class ActivityManagementPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly Picker selector = Ui.Picker("Select activity");
    private readonly Entry name = Ui.Entry("Name");
    private readonly Editor shortDescription = Ui.Editor("Short description");
    private readonly Editor description = Ui.Editor("Description");
    private readonly Picker kind = Ui.Picker("Type");
    private readonly Entry category = Ui.Entry("Category");
    private readonly Entry country = Ui.Entry("Country");
    private readonly Entry city = Ui.Entry("City");
    private readonly Entry location = Ui.Entry("Location");
    private readonly Entry mapLocation = Ui.Entry("Map URL", Keyboard.Url);
    private readonly Entry price = Ui.Entry("Price", Keyboard.Numeric);
    private readonly Entry currency = Ui.Entry("Currency");
    private readonly Entry duration = Ui.Entry("Duration");
    private readonly Entry minimumAge = Ui.Entry("Minimum age (optional)", Keyboard.Numeric);
    private readonly Entry certification = Ui.Entry("Minimum certification");
    private readonly Entry capacity = Ui.Entry("Maximum participants", Keyboard.Numeric);
    private readonly Editor included = Ui.Editor("Included");
    private readonly Editor notIncluded = Ui.Editor("Not included");
    private readonly Editor requirements = Ui.Editor("Requirements");
    private readonly Switch requiresBoat = new();
    private readonly Switch published = new();
    private readonly Label state = Ui.StateLabel();
    private readonly VerticalStackLayout photos = new() { Spacing = 8 };
    private readonly Button save = Ui.Primary("Save activity");
    private readonly Button upload = Ui.Primary("Add photo");
    private List<ActivityCatalogItem> activities = [];
    private ActivityCatalogItem? selected;

    public ActivityManagementPage(DiveHubApiClient api)
    {
        this.api = api;
        Ui.ApplyPage(this);
        Title = "Management";
        kind.ItemsSource = new[] { "Dive", "Course" };
        kind.SelectedIndex = 0;
        currency.Text = "EUR";
        currency.MaxLength = 3;
        selector.SelectedIndexChanged += async (_, _) => await SelectAsync();
        save.Clicked += async (_, _) => await SaveAsync();
        upload.Clicked += async (_, _) => await UploadAsync();
        var add = Ui.Primary("New activity");
        add.Clicked += (_, _) => ClearForm();

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 40),
                Spacing = 16,
                Children =
                {
                    Ui.PageTitle("Activity management"),
                    Ui.Caption("Maintain activity details, pricing, publication and existing photos."),
                    state,
                    selector,
                    add,
                    Ui.Card(
                        Ui.Field("Name", name), Ui.Field("Short description", shortDescription), Ui.Field("Description", description), Ui.Field("Type", kind),
                        Ui.Field("Category", category), Ui.Field("Country", country), Ui.Field("City", city), Ui.Field("Location", location), Ui.Field("Map URL", mapLocation),
                        Ui.Field("Price", price), Ui.Field("Currency", currency), Ui.Field("Duration", duration), Ui.Field("Minimum age", minimumAge),
                        Ui.Field("Minimum certification", certification), Ui.Field("Maximum participants", capacity), Ui.Field("Included", included),
                        Ui.Field("Not included", notIncluded), Ui.Field("Requirements", requirements),
                        SwitchRow("Requires boat", requiresBoat),
                        SwitchRow("Published", published),
                        save),
                    Ui.Subheading("Photos"),
                    upload,
                    photos
                }
            }
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (activities.Count == 0)
            await LoadAsync();
    }

    private async Task LoadAsync(int? selectId = null)
    {
        state.Text = "Loading catalog…";
        try
        {
            activities = await api.GetAdminActivitiesAsync();
            selector.ItemsSource = activities.Select(x => $"#{x.Id} · {x.Name}").ToList();
            var index = selectId.HasValue ? activities.FindIndex(x => x.Id == selectId) : -1;
            selector.SelectedIndex = index >= 0 ? index : activities.Count > 0 ? 0 : -1;
            if (activities.Count == 0)
            {
                state.Text = "No activities yet. Create the first one.";
                ClearForm();
            }
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            state.Text = Ui.Friendly(ex);
        }
    }

    private async Task SelectAsync()
    {
        if (selector.SelectedIndex < 0 || selector.SelectedIndex >= activities.Count)
            return;
        var x = activities[selector.SelectedIndex];
        selected = x;
        name.Text = x.Name;
        shortDescription.Text = x.ShortDescription;
        description.Text = x.Description;
        kind.SelectedIndex = x.Kind == ActivityKind.Course ? 1 : 0;
        category.Text = x.Category;
        country.Text = x.Country;
        city.Text = x.City;
        location.Text = x.Location;
        mapLocation.Text = x.MapLocation;
        price.Text = LocalizedDecimal.Format(x.Price, CultureInfo.CurrentCulture);
        currency.Text = x.Currency;
        duration.Text = x.Duration;
        minimumAge.Text = x.MinimumAge?.ToString(CultureInfo.InvariantCulture) ?? "";
        certification.Text = x.MinimumCertification;
        capacity.Text = x.MaxParticipants?.ToString(CultureInfo.InvariantCulture) ?? "";
        included.Text = x.Included;
        notIncluded.Text = x.NotIncluded;
        requirements.Text = x.Requirements;
        requiresBoat.IsToggled = x.RequiresBoat;
        published.IsToggled = x.IsPublished;
        upload.IsEnabled = true;
        state.Text = "";
        await LoadPhotosAsync();
    }

    private void ClearForm()
    {
        selected = null;
        selector.SelectedIndex = -1;
        foreach (var input in new[] { name, category, country, city, location, mapLocation, price, duration, minimumAge, certification, capacity })
            input.Text = "";
        shortDescription.Text = description.Text = included.Text = notIncluded.Text = requirements.Text = "";
        currency.Text = "EUR";
        kind.SelectedIndex = 0;
        requiresBoat.IsToggled = published.IsToggled = false;
        photos.Clear();
        upload.IsEnabled = false;
        state.Text = "Save the activity before adding photos.";
    }

    private async Task SaveAsync()
    {
        if (!LocalizedDecimal.TryParse(price.Text, CultureInfo.CurrentCulture, out var parsedPrice) ||
            !int.TryParse(capacity.Text, out var parsedCapacity))
        {
            await DisplayAlertAsync("Check values", "Enter a valid price and maximum participant count.", "OK");
            return;
        }

        int? parsedAge = null;
        if (!string.IsNullOrWhiteSpace(minimumAge.Text))
        {
            if (!int.TryParse(minimumAge.Text, out var parsedMinimumAge))
            {
                await DisplayAlertAsync("Check age", "Enter a valid minimum age or leave it empty.", "OK");
                return;
            }

            parsedAge = parsedMinimumAge;
        }

        save.IsEnabled = false;
        try
        {
            var request = new SaveActivityCatalogRequest(
                name.Text ?? "",
                description.Text ?? "",
                kind.SelectedIndex == 1 ? ActivityKind.Course : ActivityKind.Dive,
                parsedPrice,
                (currency.Text ?? "").ToUpperInvariant(),
                shortDescription.Text ?? "",
                category.Text ?? "",
                country.Text ?? "",
                city.Text ?? "",
                location.Text ?? "",
                mapLocation.Text ?? "",
                duration.Text ?? "",
                parsedAge,
                certification.Text ?? "",
                parsedCapacity,
                included.Text ?? "",
                notIncluded.Text ?? "",
                requirements.Text ?? "",
                requiresBoat.IsToggled);
            var saved = await api.SaveActivityAsync(selected?.Id, request);
            if (saved.IsPublished != published.IsToggled)
                saved = await api.SetActivityPublicationAsync(saved.Id, published.IsToggled);
            await LoadAsync(saved.Id);
            await DisplayAlertAsync("Saved", "Activity and price information were saved.", "OK");
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            await DisplayAlertAsync("Could not save", Ui.Friendly(ex), "OK");
        }
        finally
        {
            save.IsEnabled = true;
        }
    }

    private async Task LoadPhotosAsync()
    {
        photos.Clear();
        if (selected is null)
            return;
        var items = await api.GetAdminActivityPhotosAsync(selected.Id);
        foreach (var photo in items)
        {
            var delete = Ui.Danger("Delete");
            delete.Clicked += async (_, _) =>
            {
                if (await DisplayAlertAsync("Delete photo", "Delete this activity photo?", "Delete", "Back"))
                {
                    await api.DeleteActivityPhotoAsync(selected.Id, photo.Id);
                    await LoadPhotosAsync();
                }
            };
            photos.Add(Ui.Card(Ui.Body(photo.AltText), delete));
        }
        if (items.Count == 0)
            photos.Add(Ui.Caption("No photos for this activity."));
    }

    private async Task UploadAsync()
    {
        if (selected is null)
            return;
        var file = (await MediaPicker.Default.PickPhotosAsync()).FirstOrDefault();
        if (file is null)
            return;
        var alt = await DisplayPromptAsync(
            "Photo description",
            "Describe the photo for accessibility.",
            "Upload",
            "Back",
            maxLength: 300);
        if (string.IsNullOrWhiteSpace(alt))
            return;
        upload.IsEnabled = false;
        try
        {
            await api.UploadActivityPhotoAsync(selected.Id, file, alt.Trim());
            await LoadPhotosAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            await DisplayAlertAsync("Upload failed", Ui.Friendly(ex), "OK");
        }
        finally
        {
            upload.IsEnabled = true;
        }
    }

    private static HorizontalStackLayout SwitchRow(string label, Switch control) => new()
    {
        Spacing = 8,
        Children = { new Label { Text = label, TextColor = Theme.Text, VerticalTextAlignment = TextAlignment.Center }, control }
    };
}
