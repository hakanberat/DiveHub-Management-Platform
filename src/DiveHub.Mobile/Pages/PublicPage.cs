using DiveHub.Application;
using DiveHub.Domain;

namespace DiveHub.Mobile;

public sealed record ActivityTile(BookableActivity Item, string? PhotoUrl)
{
    public bool HasPhoto => Ui.HasText(PhotoUrl);
    public string Category => Item.Kind == ActivityKind.Course ? "Course" : "Dive activity";
    public string Price => $"{Item.Price:0.##} {Item.Currency}";
    public string Summary => Ui.HasText(Item.Description) ? Item.Description : "Details available on request.";
}

public sealed record DiveSiteTile(DiveSite Item, string? PhotoUrl)
{
    public bool HasPhoto => Ui.HasText(PhotoUrl);
    public string Depth => Item.MaximumDepthMeters is int depth ? $"Maximum depth {depth} m" : "Depth information on request";
}

public sealed record InstructorTile(InstructorItem Item, string? PhotoUrl)
{
    public bool HasPhoto => Ui.HasText(PhotoUrl);
    public string Certification => string.Join(" · ", new[] { Item.CertificationAgency, Item.CertificationNumber }.Where(Ui.HasText));
}

public sealed class HomePage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly SessionService session;
    private readonly VerticalStackLayout body = new() { Spacing = Ui.SectionSpacing };
    private readonly Label state = Ui.StateLabel();
    private bool loaded;

    public HomePage(DiveHubApiClient api, SessionService session)
    {
        this.api = api;
        this.session = session;
        Ui.ApplyPage(this);

        var retry = Ui.Primary("Try again");
        retry.Clicked += async (_, _) => await LoadAsync();
        state.Text = "Loading Dive Hub…";

        Content = new RefreshView
        {
            Command = new Command(async () => await LoadAsync()),
            Content = new ScrollView
            {
                Content = new VerticalStackLayout
                {
                    Padding = new Thickness(Ui.PagePadding, 18, Ui.PagePadding, 36),
                    Spacing = 18,
                    Children = { state, body }
                }
            }
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!loaded)
            await LoadAsync();
    }

    private async Task LoadAsync()
    {
        state.Text = "Loading Dive Hub…";
        state.IsVisible = true;
        body.Clear();

        try
        {
            var siteTask = api.GetSiteAsync();
            var activityTask = api.GetActivitiesAsync();
            var diveSiteTask = api.GetDiveSitesAsync();
            var instructorTask = api.GetPublicInstructorsAsync();
            await Task.WhenAll(siteTask, activityTask, diveSiteTask, instructorTask);

            var site = await siteTask;
            var activities = await activityTask;
            var sites = await diveSiteTask;
            var instructors = await instructorTask;
            var featured = await BuildActivityTilesAsync(activities.Take(5));

            body.Add(BuildHero(site, featured.FirstOrDefault()?.PhotoUrl));
            body.Add(BuildCategories(activities.Count, sites.Count, instructors.Count));

            if (featured.Count > 0)
            {
                body.Add(Ui.SectionTitle("Featured experiences"));
                body.Add(BuildFeatured(featured));
            }

            var contact = BuildContact(site);
            if (contact is not null)
            {
                body.Add(Ui.SectionTitle("Contact Dive Hub"));
                body.Add(contact);
            }

            state.IsVisible = false;
            loaded = true;
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            state.Text = Ui.Friendly(ex);
            state.IsVisible = true;
            body.Add(Ui.State("↻", "Could not load", state.Text, RetryButton()));
        }
    }

    private View BuildHero(SiteSettings site, string? photoUrl)
    {
        var hero = Ui.Card(
            new Image { Source = "divehub_logo.png", HeightRequest = 76, HorizontalOptions = LayoutOptions.Start, Aspect = Aspect.AspectFit },
            new Label
            {
                Text = session.User is null ? "Dive deeper with confidence" : $"Welcome, {session.User.FullName}",
                FontSize = 27,
                FontAttributes = FontAttributes.Bold,
                TextColor = Colors.White
            },
            new Label
            {
                Text = Ui.HasText(site.Description) ? site.Description : "Professional diving experiences, courses and local expertise.",
                TextColor = Color.FromArgb("#D9F3F4"),
                FontSize = 15,
                LineBreakMode = LineBreakMode.WordWrap
            });
        hero.BackgroundColor = Theme.Navy;
        hero.Padding = 22;
        if (Ui.HasText(photoUrl))
            hero.Insert(1, Ui.RemoteImage(photoUrl, 176));
        return hero;
    }

    private View BuildCategories(int activities, int sites, int instructors)
    {
        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) },
            ColumnSpacing = 12,
            RowSpacing = 12
        };
        grid.Add(Category("◌", "Activities", $"{activities} experiences", ExploreMode.Activities), 0, 0);
        grid.Add(Category("◎", "Courses", "Build your skills", ExploreMode.Courses), 1, 0);
        grid.Add(Category("⌖", "Dive Sites", $"{sites} locations", ExploreMode.DiveSites), 0, 1);
        grid.Add(Category("♢", "Instructors", $"{instructors} professionals", ExploreMode.Instructors), 1, 1);
        return grid;
    }

    private View Category(string icon, string title, string detail, ExploreMode mode)
    {
        var card = Ui.Card(
            new Label { Text = icon, FontSize = 26, TextColor = Theme.Turquoise },
            new Label { Text = title, FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Theme.Text },
            Ui.Caption(detail));
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await Navigation.PushAsync(new ExplorePage(api, session, mode));
        card.GestureRecognizers.Add(tap);
        return card;
    }

    private CollectionView BuildFeatured(List<ActivityTile> items)
    {
        var view = new CollectionView
        {
            HeightRequest = 310,
            ItemsSource = items,
            SelectionMode = SelectionMode.Single,
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Horizontal) { ItemSpacing = 14 },
            ItemTemplate = ActivityTemplate(270)
        };
        view.SelectionChanged += async (_, e) =>
        {
            if (e.CurrentSelection.FirstOrDefault() is ActivityTile tile)
                await Navigation.PushAsync(new ActivityDetailPage(api, session, tile));
            view.SelectedItem = null;
        };
        return view;
    }

    private static DataTemplate ActivityTemplate(double width = -1) => new(() =>
    {
        var image = new Image { HeightRequest = 148, Aspect = Aspect.AspectFill };
        image.SetBinding(Image.SourceProperty, nameof(ActivityTile.PhotoUrl));
        image.SetBinding(IsVisibleProperty, nameof(ActivityTile.HasPhoto));
        var category = Ui.Caption("");
        category.SetBinding(Label.TextProperty, nameof(ActivityTile.Category));
        category.TextColor = Theme.Turquoise;
        var name = Ui.SectionTitle("");
        name.SetBinding(Label.TextProperty, "Item.Name");
        var price = Ui.Body("");
        price.FontAttributes = FontAttributes.Bold;
        price.SetBinding(Label.TextProperty, nameof(ActivityTile.Price));
        var card = Ui.Card(image, category, name, price);
        card.WidthRequest = width;
        card.Margin = new Thickness(2, 2, 2, 8);
        return card;
    });

    private View? BuildContact(SiteSettings site)
    {
        var rows = new VerticalStackLayout { Spacing = 10 };
        AddContact(rows, "⌖", site.Address);
        AddContact(rows, "☎", site.Phone);
        AddContact(rows, "✉", site.Email);
        AddContact(rows, "◉", site.Website);
        return rows.Count == 0 ? null : Ui.Card(rows);
    }

    private static void AddContact(VerticalStackLayout rows, string icon, string? value)
    {
        if (!Ui.HasText(value))
            return;
        rows.Add(new HorizontalStackLayout
        {
            Spacing = 12,
            Children =
            {
                new Label { Text = icon, TextColor = Theme.Turquoise, FontSize = 18 },
                Ui.Body(value)
            }
        });
    }

    private async Task<List<ActivityTile>> BuildActivityTilesAsync(IEnumerable<BookableActivity> source)
    {
        var tasks = source.Select(async item =>
        {
            var photos = await api.GetActivityPhotosAsync(item.Id);
            var photo = photos.FirstOrDefault();
            var url = photo is null ? null : await api.AbsoluteUrlAsync($"/api/public/activities/{item.Id}/photos/{photo.Id}/file");
            return new ActivityTile(item, url);
        });
        return (await Task.WhenAll(tasks)).ToList();
    }

    private Button RetryButton()
    {
        var retry = Ui.Primary("Try again");
        retry.Clicked += async (_, _) => await LoadAsync();
        return retry;
    }
}

public enum ExploreMode { Activities, Courses, DiveSites, Instructors }

public sealed class ExplorePage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly SessionService session;
    private readonly CollectionView list = new() { SelectionMode = SelectionMode.Single };
    private readonly Label state = Ui.StateLabel();
    private ExploreMode mode;
    private List<ActivityTile> activities = [];
    private List<DiveSiteTile> sites = [];
    private List<InstructorTile> instructors = [];
    private bool loaded;

    public ExplorePage(DiveHubApiClient api, SessionService session, ExploreMode initial = ExploreMode.Activities)
    {
        this.api = api;
        this.session = session;
        mode = initial;
        Ui.ApplyPage(this);

        var filters = new HorizontalStackLayout { Spacing = 8 };
        foreach (var option in Enum.GetValues<ExploreMode>())
        {
            var button = Ui.Secondary(option switch
            {
                ExploreMode.DiveSites => "Dive sites",
                ExploreMode.Instructors => "Instructors",
                ExploreMode.Courses => "Courses",
                _ => "Activities"
            });
            button.Padding = new Thickness(14, 8);
            button.MinimumHeightRequest = 40;
            button.Clicked += (_, _) => { mode = option; Render(); };
            filters.Add(button);
        }

        list.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 14 };
        list.SelectionChanged += async (_, e) => await OpenSelectedAsync(e.CurrentSelection.FirstOrDefault());

        var pageGrid = new Grid
        {
            Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 0),
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star)
            }
        };
        pageGrid.Add(Ui.PageTitle("Explore"), 0, 0);
        pageGrid.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = filters, Margin = new Thickness(0, 14, 0, 8) }, 0, 1);
        pageGrid.Add(state, 0, 2);
        pageGrid.Add(list, 0, 3);
        Content = pageGrid;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!loaded)
            await LoadAsync();
    }

    private async Task LoadAsync()
    {
        state.Text = "Loading experiences…";
        state.IsVisible = true;
        try
        {
            var activityTask = api.GetActivitiesAsync();
            var siteTask = api.GetDiveSitesAsync();
            var instructorTask = api.GetPublicInstructorsAsync();
            await Task.WhenAll(activityTask, siteTask, instructorTask);

            activities = await BuildActivityTilesAsync(await activityTask);
            sites = await BuildDiveSiteTilesAsync(await siteTask);
            instructors = await BuildInstructorTilesAsync(await instructorTask);
            loaded = true;
            Render();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            state.Text = Ui.Friendly(ex);
        }
    }

    private void Render()
    {
        state.IsVisible = false;
        switch (mode)
        {
            case ExploreMode.Courses:
                list.ItemsSource = activities.Where(x => x.Item.Kind == ActivityKind.Course).ToList();
                list.ItemTemplate = ActivityTemplate();
                break;
            case ExploreMode.DiveSites:
                list.ItemsSource = sites;
                list.ItemTemplate = DiveSiteTemplate();
                break;
            case ExploreMode.Instructors:
                list.ItemsSource = instructors;
                list.ItemTemplate = InstructorTemplate();
                break;
            default:
                list.ItemsSource = activities.Where(x => x.Item.Kind == ActivityKind.Dive).ToList();
                list.ItemTemplate = ActivityTemplate();
                break;
        }

        var empty = list.ItemsSource is System.Collections.ICollection collection && collection.Count == 0;
        state.Text = empty ? "Nothing has been published in this category yet." : "";
        state.IsVisible = empty;
    }

    private async Task OpenSelectedAsync(object? selected)
    {
        list.SelectedItem = null;
        switch (selected)
        {
            case ActivityTile activity:
                await Navigation.PushAsync(new ActivityDetailPage(api, session, activity));
                break;
            case DiveSiteTile site:
                await Navigation.PushAsync(new DiveSiteDetailPage(site));
                break;
            case InstructorTile instructor:
                await Navigation.PushAsync(new InstructorDetailPage(instructor));
                break;
        }
    }

    private static DataTemplate ActivityTemplate() => new(() =>
    {
        var image = new Image { HeightRequest = 180, Aspect = Aspect.AspectFill };
        image.SetBinding(Image.SourceProperty, nameof(ActivityTile.PhotoUrl));
        image.SetBinding(IsVisibleProperty, nameof(ActivityTile.HasPhoto));
        var category = Ui.Caption(""); category.TextColor = Theme.Turquoise; category.SetBinding(Label.TextProperty, nameof(ActivityTile.Category));
        var name = Ui.SectionTitle(""); name.SetBinding(Label.TextProperty, "Item.Name");
        var summary = Ui.Body(""); summary.MaxLines = 3; summary.SetBinding(Label.TextProperty, nameof(ActivityTile.Summary));
        var price = Ui.Body(""); price.FontAttributes = FontAttributes.Bold; price.SetBinding(Label.TextProperty, nameof(ActivityTile.Price));
        return Ui.Card(image, category, name, summary, price);
    });

    private static DataTemplate DiveSiteTemplate() => new(() =>
    {
        var image = new Image { HeightRequest = 180, Aspect = Aspect.AspectFill };
        image.SetBinding(Image.SourceProperty, nameof(DiveSiteTile.PhotoUrl));
        image.SetBinding(IsVisibleProperty, nameof(DiveSiteTile.HasPhoto));
        var name = Ui.SectionTitle(""); name.SetBinding(Label.TextProperty, "Item.Name");
        var depth = Ui.Caption(""); depth.SetBinding(Label.TextProperty, nameof(DiveSiteTile.Depth));
        var description = Ui.Body(""); description.MaxLines = 3; description.SetBinding(Label.TextProperty, "Item.Description");
        return Ui.Card(image, name, depth, description);
    });

    private static DataTemplate InstructorTemplate() => new(() =>
    {
        var image = new Image { HeightRequest = 190, Aspect = Aspect.AspectFill };
        image.SetBinding(Image.SourceProperty, nameof(InstructorTile.PhotoUrl));
        image.SetBinding(IsVisibleProperty, nameof(InstructorTile.HasPhoto));
        var name = Ui.SectionTitle(""); name.SetBinding(Label.TextProperty, "Item.FullName");
        var certification = Ui.Caption(""); certification.SetBinding(Label.TextProperty, nameof(InstructorTile.Certification));
        var biography = Ui.Body(""); biography.MaxLines = 3; biography.SetBinding(Label.TextProperty, "Item.Biography");
        return Ui.Card(image, name, certification, biography);
    });

    private async Task<List<ActivityTile>> BuildActivityTilesAsync(IEnumerable<BookableActivity> source) =>
        (await Task.WhenAll(source.Select(async item =>
        {
            var photo = (await api.GetActivityPhotosAsync(item.Id)).FirstOrDefault();
            var url = photo is null ? null : await api.AbsoluteUrlAsync($"/api/public/activities/{item.Id}/photos/{photo.Id}/file");
            return new ActivityTile(item, url);
        }))).ToList();

    private async Task<List<DiveSiteTile>> BuildDiveSiteTilesAsync(IEnumerable<DiveSite> source) =>
        (await Task.WhenAll(source.Select(async item =>
        {
            var photo = (await api.GetDiveSitePhotosAsync(item.Id)).FirstOrDefault();
            var url = photo is null ? null : await api.AbsoluteUrlAsync($"/api/public/dive-sites/{item.Id}/photos/{photo.Id}/file");
            return new DiveSiteTile(item, url);
        }))).ToList();

    private async Task<List<InstructorTile>> BuildInstructorTilesAsync(IEnumerable<InstructorItem> source) =>
        (await Task.WhenAll(source.Select(async item =>
        {
            var photo = await api.GetInstructorPhotoAsync(item.Id);
            var url = photo is null ? null : await api.AbsoluteUrlAsync($"/api/public/instructors/{item.Id}/photo/file");
            return new InstructorTile(item, url);
        }))).ToList();
}

public sealed class ActivityDetailPage : ContentPage
{
    public ActivityDetailPage(DiveHubApiClient api, SessionService session, ActivityTile tile)
    {
        Title = tile.Item.Name;
        Ui.ApplyPage(this);
        var book = Ui.Primary("Book now");
        book.Clicked += async (_, _) =>
        {
            if (session.User is null)
            {
                await DisplayAlertAsync("Sign in required", "Sign in or create an account before booking.", "OK");
                return;
            }
            if (session.User.IsAdmin)
            {
                await DisplayAlertAsync("Customer booking", "Admin accounts cannot create customer reservations.", "OK");
                return;
            }
            await App.OpenBookingAsync(tile.Item.Id);
        };

        var details = new VerticalStackLayout { Spacing = 12 };
        AddDetail(details, "Type", tile.Category);
        AddDetail(details, "Price", tile.Price);
        AddDetail(details, "Capacity", $"Up to {tile.Item.MaxParticipants} participants");
        AddDetail(details, "Boat", tile.Item.RequiresBoat ? "Boat required" : "Boat not required");

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 36),
                Spacing = 18,
                Children =
                {
                    Ui.RemoteImage(tile.PhotoUrl, 240),
                    Ui.Caption(tile.Category),
                    Ui.PageTitle(tile.Item.Name),
                    Ui.Body(tile.Item.Description),
                    Ui.Card(details),
                    book
                }
            }
        };
    }

    private static void AddDetail(VerticalStackLayout stack, string label, string value)
    {
        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(new GridLength(0.38, GridUnitType.Star)), new ColumnDefinition(GridLength.Star) }
        };
        grid.Add(new Label { Text = label, TextColor = Theme.Muted, FontAttributes = FontAttributes.Bold }, 0, 0);
        grid.Add(Ui.Body(value), 1, 0);
        stack.Add(grid);
    }
}

public sealed class DiveSiteDetailPage : ContentPage
{
    public DiveSiteDetailPage(DiveSiteTile tile)
    {
        Title = tile.Item.Name;
        Ui.ApplyPage(this);
        var stack = new VerticalStackLayout
        {
            Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 36),
            Spacing = 18,
            Children = { Ui.RemoteImage(tile.PhotoUrl, 240), Ui.PageTitle(tile.Item.Name), Ui.Caption(tile.Depth) }
        };
        if (Ui.HasText(tile.Item.Description))
            stack.Add(Ui.Body(tile.Item.Description));
        if (tile.Item.Latitude.HasValue && tile.Item.Longitude.HasValue)
            stack.Add(Ui.Card(Ui.SectionTitle("Location"), Ui.Body($"{tile.Item.Latitude:0.######}, {tile.Item.Longitude:0.######}")));
        Content = new ScrollView { Content = stack };
    }
}

public sealed class InstructorDetailPage : ContentPage
{
    public InstructorDetailPage(InstructorTile tile)
    {
        Title = tile.Item.FullName;
        Ui.ApplyPage(this);
        var stack = new VerticalStackLayout
        {
            Padding = new Thickness(Ui.PagePadding, 16, Ui.PagePadding, 36),
            Spacing = 18,
            Children = { Ui.RemoteImage(tile.PhotoUrl, 280), Ui.PageTitle(tile.Item.FullName) }
        };
        if (Ui.HasText(tile.Certification))
            stack.Add(Ui.Card(Ui.SectionTitle("Certification"), Ui.Body(tile.Certification)));
        if (Ui.HasText(tile.Item.Biography))
            stack.Add(Ui.Card(Ui.SectionTitle("Professional profile"), Ui.Body(tile.Item.Biography)));
        Content = new ScrollView { Content = stack };
    }
}
