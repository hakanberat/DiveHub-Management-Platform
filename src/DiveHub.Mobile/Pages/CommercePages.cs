using DiveHub.Application;
using DiveHub.Domain;
using Microsoft.Maui.Layouts;

namespace DiveHub.Mobile;

public sealed class StorePage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly SessionService session;
    private readonly VerticalStackLayout body = new() { Spacing = 16 };
    private readonly Label state = Ui.StateLabel();
    private readonly Entry search = Ui.Entry("Search products");
    private readonly Picker category = Ui.Picker("All categories");
    private readonly Picker brand = Ui.Picker("All brands");
    private readonly Picker collection = Ui.Picker("All collections");
    private readonly Button loadMore = Ui.Secondary("Load more");
    private bool lookupsLoaded;
    private bool loading;
    private int currentPage;
    private int totalProducts;

    public StorePage(DiveHubApiClient api, SessionService session)
    {
        this.api = api;
        this.session = session;
        Title = "Store";
        Ui.ApplyPage(this);

        var searchButton = Ui.Secondary("Search");
        searchButton.Clicked += async (_, _) => await LoadAsync();
        var cart = Ui.Primary("Cart");
        cart.Clicked += async (_, _) => await Navigation.PushAsync(new CommerceCartPage(api, session));
        var orders = Ui.Secondary("Orders");
        orders.Clicked += async (_, _) =>
        {
            if (session.User?.IsCustomer != true)
            {
                await DisplayAlertAsync("Sign in required", "Sign in with a customer account to view orders.", "OK");
                return;
            }
            await Navigation.PushAsync(new CommerceOrdersPage(api));
        };
        var support = Ui.Secondary("Support");
        support.Clicked += async (_, _) =>
        {
            if (session.User?.IsCustomer != true)
            {
                await DisplayAlertAsync("Sign in required", "Sign in with a customer account to contact support.", "OK");
                return;
            }
            await Navigation.PushAsync(new CommerceSupportPage(api));
        };
        var wishlist = Ui.Secondary("Wishlist");
        wishlist.Clicked += async (_, _) =>
        {
            if (session.User?.IsCustomer != true)
            {
                await DisplayAlertAsync("Sign in required", "Sign in with a customer account to use your wishlist.", "OK");
                return;
            }
            await Navigation.PushAsync(new CommerceWishlistPage(api, session));
        };
        category.ItemDisplayBinding = new Binding(nameof(CommerceLookupItem.Name));
        brand.ItemDisplayBinding = new Binding(nameof(CommerceLookupItem.Name));
        collection.ItemDisplayBinding = new Binding(nameof(CommerceLookupItem.Name));
        category.SelectedIndexChanged += async (_, _) => await LoadAsync();
        brand.SelectedIndexChanged += async (_, _) => await LoadAsync();
        collection.SelectedIndexChanged += async (_, _) => await LoadAsync();
        loadMore.Clicked += async (_, _) => await LoadAsync(append: true);
        loadMore.IsVisible = false;

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 18, Ui.PagePadding, 40),
                Spacing = 18,
                Children =
                {
                    Ui.PageTitle("Dive equipment"),
                    Ui.Caption("Live pricing, stock and promotions from Dive Hub."),
                    Ui.Card(
                        Ui.Field("Search", search),
                        Ui.Field("Category", category),
                        Ui.Field("Brand", brand),
                        Ui.Field("Collection", collection),
                        searchButton),
                    new FlexLayout { Direction = FlexDirection.Row, Wrap = FlexWrap.Wrap, JustifyContent = FlexJustify.Start, Children = { cart, orders, wishlist, support } },
                    state,
                    body,
                    loadMore
                }
            }
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private async Task LoadAsync(bool append = false)
    {
        if (loading)
            return;
        loading = true;
        if (!append)
        {
            body.Clear();
            currentPage = 0;
            totalProducts = 0;
        }
        state.Text = "Loading store…";
        loadMore.IsEnabled = false;
        try
        {
            if (!lookupsLoaded)
            {
                var categoriesTask = api.GetCommerceLookupsAsync("categories");
                var brandsTask = api.GetCommerceLookupsAsync("brands");
                var collectionsTask = api.GetCommerceLookupsAsync("collections");
                await Task.WhenAll(categoriesTask, brandsTask, collectionsTask);
                category.ItemsSource = WithAll("All categories", await categoriesTask);
                brand.ItemsSource = WithAll("All brands", await brandsTask);
                collection.ItemsSource = WithAll("All collections", await collectionsTask);
                lookupsLoaded = true;
                category.SelectedIndex = brand.SelectedIndex = collection.SelectedIndex = 0;
            }
            var categoryId = category.SelectedItem is CommerceLookupItem { Id: > 0 } selected
                ? selected.Id
                : (int?)null;
            var brandId = brand.SelectedItem is CommerceLookupItem { Id: > 0 } selectedBrand
                ? selectedBrand.Id
                : (int?)null;
            var collectionId = collection.SelectedItem is CommerceLookupItem { Id: > 0 } selectedCollection
                ? selectedCollection.Id
                : (int?)null;
            var products = await api.GetStoreProductsAsync(
                search.Text,
                categoryId,
                brandId,
                collectionId,
                currentPage + 1,
                20);
            currentPage = products.Page;
            totalProducts = products.Total;
            state.Text = totalProducts == 0 ? "No matching products." : $"Showing {Math.Min(currentPage * products.PageSize, totalProducts)} of {totalProducts}";
            foreach (var product in products.Items)
                body.Add(await ProductCardAsync(product));
            loadMore.IsVisible = currentPage * products.PageSize < totalProducts;
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            state.TextColor = Theme.Danger;
            state.Text = Ui.Friendly(ex);
        }
        finally
        {
            loading = false;
            loadMore.IsEnabled = true;
        }
    }

    private static List<CommerceLookupItem> WithAll(
        string title,
        IEnumerable<CommerceLookupItem> items) =>
        [new(0, title, "", true), .. items];

    private async Task<View> ProductCardAsync(CommerceProductItem product)
    {
        var children = new List<View>();
        if (product.Images.FirstOrDefault() is { } image)
        {
            children.Add(Ui.RemoteImage(
                await api.AbsoluteUrlAsync($"/api/public/commerce/products/{product.Id}/images/{image.Id}/file"),
                190));
        }
        children.Add(Ui.Caption($"{product.Brand} · {product.Category}"));
        children.Add(Ui.SectionTitle(product.Name));
        children.Add(Ui.Body(product.ShortDescription));

        var variant = product.Variants.FirstOrDefault(x => x.IsActive);
        if (product.IsUpcoming)
        {
            children.Add(Ui.Caption("Upcoming release"));
        }
        else if (variant is not null)
        {
            children.Add(Ui.SectionTitle($"{variant.Price:0.00} {variant.Currency}"));
            var add = Ui.Primary(variant.Stock > 0 ? "Add to cart" : "Out of stock");
            add.IsEnabled = variant.Stock > 0;
            add.Clicked += async (_, _) =>
            {
                add.IsEnabled = false;
                try
                {
                    await api.AddCartItemAsync(variant.Id, 1);
                    await DisplayAlertAsync("Cart updated", $"{product.Name} was added to your cart.", "OK");
                }
                catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
                {
                    await DisplayAlertAsync("Could not add item", Ui.Friendly(ex), "OK");
                }
                finally { add.IsEnabled = variant.Stock > 0; }
            };
            children.Add(add);
        }
        var details = Ui.Secondary("View details");
        details.Clicked += async (_, _) => await Navigation.PushAsync(
            new CommerceProductPage(api, session, product.Slug));
        children.Add(details);
        return Ui.Card([.. children]);
    }
}

public sealed class CommerceProductPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly SessionService session;
    private readonly string slug;
    private readonly VerticalStackLayout body = new() { Spacing = 16 };
    private readonly Label state = Ui.StateLabel();

    public CommerceProductPage(DiveHubApiClient api, SessionService session, string slug)
    {
        this.api = api;
        this.session = session;
        this.slug = slug;
        Ui.ApplyPage(this);
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = new Thickness(Ui.PagePadding, 18, Ui.PagePadding, 40), Spacing = 18, Children = { state, body } } };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        body.Clear(); state.Text = "Loading product…";
        try
        {
            var product = await api.GetStoreProductAsync(slug);
            Title = product.Name;
            state.Text = "";
            if (product.Images.FirstOrDefault() is { } image)
                body.Add(Ui.RemoteImage(await api.AbsoluteUrlAsync($"/api/public/commerce/products/{product.Id}/images/{image.Id}/file"), 260));
            body.Add(Ui.Caption($"{product.Brand} · {product.Category}"));
            body.Add(Ui.PageTitle(product.Name));
            body.Add(Ui.Body(product.Description));
            if (session.User?.IsCustomer == true)
            {
                var wish = Ui.Secondary("Save to wishlist");
                wish.Clicked += async (_, _) =>
                {
                    try { await api.AddWishlistAsync(product.Id); await DisplayAlertAsync("Saved", "Product added to your wishlist.", "OK"); }
                    catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException) { await DisplayAlertAsync("Not saved", Ui.Friendly(ex), "OK"); }
                };
                body.Add(wish);
            }
            foreach (var variant in product.Variants.Where(x => x.IsActive))
            {
                var add = Ui.Primary(variant.Stock > 0 ? "Add to cart" : "Out of stock");
                add.IsEnabled = variant.Stock > 0 && !product.IsUpcoming;
                add.Clicked += async (_, _) =>
                {
                    try { await api.AddCartItemAsync(variant.Id, 1); await DisplayAlertAsync("Cart updated", "Variant added to cart.", "OK"); }
                    catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException) { await DisplayAlertAsync("Not added", Ui.Friendly(ex), "OK"); }
                };
                body.Add(Ui.Card(Ui.SectionTitle(variant.Name), Ui.Caption($"SKU {variant.Sku} · stock {variant.Stock}"), Ui.Body($"{variant.Price:0.00} {variant.Currency}"), add));
            }
            if (product.Attributes.Count > 0)
            {
                var specs = new VerticalStackLayout { Spacing = 8 };
                foreach (var attribute in product.Attributes)
                    specs.Add(Ui.Body($"{attribute.Name}: {attribute.Value} {attribute.Unit}"));
                body.Add(Ui.Card(Ui.SectionTitle("Technical details"), specs));
            }
            var reviews = await api.GetProductReviewsAsync(product.Id);
            var reviewStack = new VerticalStackLayout { Spacing = 10 };
            foreach (var review in reviews)
                reviewStack.Add(Ui.Card(Ui.SectionTitle(review.Title), Ui.Body(review.Content)));
            body.Add(Ui.SectionTitle("Customer reviews"));
            body.Add(reviews.Count == 0 ? Ui.Caption("No approved reviews yet.") : reviewStack);
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
    }
}

public sealed class CommerceCartPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly SessionService session;
    private readonly VerticalStackLayout body = new() { Spacing = 16 };
    private readonly Label state = Ui.StateLabel();

    public CommerceCartPage(DiveHubApiClient api, SessionService session)
    {
        this.api = api;
        this.session = session;
        Title = "Cart";
        Ui.ApplyPage(this);
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 18, Ui.PagePadding, 40),
                Spacing = 18,
                Children = { Ui.PageTitle("Your cart"), state, body }
            }
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        body.Clear();
        state.TextColor = Theme.Muted;
        state.Text = "Loading cart…";
        try
        {
            var cart = await api.GetCartAsync();
            if (cart.Items.Count == 0)
            {
                state.Text = "Your cart is empty.";
                return;
            }

            state.Text = "";
            foreach (var line in cart.Items)
            {
                var quantity = new Stepper { Minimum = 1, Maximum = Math.Max(1, line.Stock), Value = line.Quantity };
                var quantityText = Ui.Body($"Quantity {line.Quantity}");
                quantity.ValueChanged += (_, args) => quantityText.Text = $"Quantity {(int)args.NewValue}";
                var update = Ui.Secondary("Update");
                update.Clicked += async (_, _) => await ChangeAsync(() =>
                    api.UpdateCartItemAsync(line.Id, (int)quantity.Value, cart.Version));
                var remove = Ui.Danger("Remove");
                remove.Clicked += async (_, _) => await ChangeAsync(() =>
                    api.RemoveCartItemAsync(line.Id, cart.Version));
                body.Add(Ui.Card(
                    Ui.SectionTitle(line.ProductName),
                    Ui.Caption($"{line.VariantName} · {line.Sku}"),
                    Ui.Body($"{line.Total:0.00} {line.Currency}"),
                    quantityText,
                    quantity,
                    new HorizontalStackLayout { Spacing = 10, Children = { update, remove } }));
                if (session.User?.IsCustomer == true)
                {
                    var move = Ui.Secondary("Move to wishlist");
                    move.Clicked += async (_, _) => await ChangeAsync(() =>
                        api.MoveCartItemToWishlistAsync(line.Id, cart.Version));
                    body.Add(move);
                }
            }

            body.Add(Ui.Card(Ui.SectionTitle($"Total {cart.Total:0.00} {cart.Currency}")));
            var checkout = Ui.Primary("Continue to checkout");
            checkout.Clicked += async (_, _) =>
            {
                if (session.User?.IsCustomer != true)
                {
                    await DisplayAlertAsync("Sign in required", "Sign in with a customer account before checkout.", "OK");
                    return;
                }
                await Navigation.PushAsync(new CommerceCheckoutPage(api, cart));
            };
            body.Add(checkout);
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            state.TextColor = Theme.Danger;
            state.Text = Ui.Friendly(ex);
        }
    }

    private async Task ChangeAsync(Func<Task<ShoppingCartItemDto>> action)
    {
        try { await action(); await LoadAsync(); }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { await DisplayAlertAsync("Cart not updated", Ui.Friendly(ex), "OK"); await LoadAsync(); }
    }
}

public sealed class CommerceWishlistPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly SessionService session;
    private readonly VerticalStackLayout body = new() { Spacing = 16 };
    private readonly Label state = Ui.StateLabel();

    public CommerceWishlistPage(DiveHubApiClient api, SessionService session)
    {
        this.api = api;
        this.session = session;
        Title = "Wishlist";
        Ui.ApplyPage(this);
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = new Thickness(Ui.PagePadding, 18, Ui.PagePadding, 40), Spacing = 18, Children = { Ui.PageTitle("Wishlist"), state, body } } };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing(); body.Clear(); state.Text = "Loading wishlist…";
        try
        {
            var items = await api.GetWishlistAsync();
            state.Text = items.Count == 0 ? "Your wishlist is empty." : "";
            foreach (var item in items)
            {
                var open = Ui.Secondary("View product");
                open.Clicked += async (_, _) => await Navigation.PushAsync(
                    new CommerceProductPage(api, session, item.Product.Slug));
                var remove = Ui.Danger("Remove");
                remove.Clicked += async (_, _) =>
                {
                    try { await api.RemoveWishlistAsync(item.Product.Id); OnAppearing(); }
                    catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException) { await DisplayAlertAsync("Not removed", Ui.Friendly(ex), "OK"); }
                };
                body.Add(Ui.Card(Ui.SectionTitle(item.Product.Name), Ui.Caption(item.Product.Brand), open, remove));
            }
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
    }
}

public sealed class CommerceCheckoutPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly ShoppingCartItemDto cart;
    private readonly Guid idempotencyKey = Guid.NewGuid();
    private readonly Picker address = Ui.Picker("Delivery address");
    private readonly Label state = Ui.StateLabel();

    public CommerceCheckoutPage(DiveHubApiClient api, ShoppingCartItemDto cart)
    {
        this.api = api;
        this.cart = cart;
        Title = "Checkout";
        Ui.ApplyPage(this);
        address.ItemDisplayBinding = new Binding(nameof(CustomerAddressItem.Label));
        var add = Ui.Secondary("Add address");
        add.Clicked += async (_, _) => await Navigation.PushAsync(new CommerceAddressPage(api));
        var place = Ui.Primary($"Place order · {cart.Total:0.00} {cart.Currency}");
        place.Clicked += async (_, _) => await PlaceAsync(place);
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 18, Ui.PagePadding, 40),
                Spacing = 18,
                Children =
                {
                    Ui.PageTitle("Delivery and confirmation"),
                    Ui.Caption("Stock and current prices are checked again before the order is created."),
                    Ui.Card(Ui.Field("Address", address), add, state, place)
                }
            }
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            address.ItemsSource = await api.GetAddressesAsync();
            if (address.ItemsSource.Count > 0)
                address.SelectedIndex = 0;
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
    }

    private async Task PlaceAsync(Button button)
    {
        if (address.SelectedItem is not CustomerAddressItem selected)
        {
            state.TextColor = Theme.Danger;
            state.Text = "Select or add a delivery address.";
            return;
        }
        button.IsEnabled = false;
        try
        {
            await api.CheckoutAsync(idempotencyKey, cart.Version, selected.Id);
            await Navigation.PushAsync(new CommerceOrdersPage(api));
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
        finally { button.IsEnabled = true; }
    }
}

public sealed class CommerceAddressPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly Entry label = Ui.Entry("Home, office…");
    private readonly Entry fullName = Ui.Entry("Recipient name");
    private readonly Entry line1 = Ui.Entry("Address");
    private readonly Entry city = Ui.Entry("City");
    private readonly Entry region = Ui.Entry("Region");
    private readonly Entry postal = Ui.Entry("Postal code");
    private readonly Entry country = Ui.Entry("Country code");
    private readonly Entry phone = Ui.Entry("Phone", Keyboard.Telephone);
    private readonly Label state = Ui.StateLabel();

    public CommerceAddressPage(DiveHubApiClient api)
    {
        this.api = api;
        Title = "Add address";
        Ui.ApplyPage(this);
        country.Text = "TR";
        var save = Ui.Primary("Save address");
        save.Clicked += async (_, _) => await SaveAsync(save);
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 18, Ui.PagePadding, 40),
                Spacing = 14,
                Children =
                {
                    Ui.PageTitle("New delivery address"),
                    Ui.Field("Label", label), Ui.Field("Full name", fullName),
                    Ui.Field("Address", line1), Ui.Field("City", city),
                    Ui.Field("Region", region), Ui.Field("Postal code", postal),
                    Ui.Field("Country code", country), Ui.Field("Phone", phone),
                    state, save
                }
            }
        };
    }

    private async Task SaveAsync(Button button)
    {
        if (new[] { label.Text, fullName.Text, line1.Text, city.Text, postal.Text, country.Text, phone.Text }
            .Any(string.IsNullOrWhiteSpace))
        {
            state.TextColor = Theme.Danger;
            state.Text = "Complete all required address fields.";
            return;
        }
        button.IsEnabled = false;
        try
        {
            await api.SaveAddressAsync(new SaveAddressRequest(
                label.Text!.Trim(), fullName.Text!.Trim(), line1.Text!.Trim(), null,
                city.Text!.Trim(), string.IsNullOrWhiteSpace(region.Text) ? null : region.Text.Trim(),
                postal.Text!.Trim(), country.Text!.Trim().ToUpperInvariant(), phone.Text!.Trim()));
            await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
        finally { button.IsEnabled = true; }
    }
}

public sealed class CommerceOrdersPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly VerticalStackLayout body = new() { Spacing = 16 };
    private readonly Label state = Ui.StateLabel();

    public CommerceOrdersPage(DiveHubApiClient api)
    {
        this.api = api;
        Title = "Orders";
        Ui.ApplyPage(this);
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = new Thickness(Ui.PagePadding, 18, Ui.PagePadding, 40), Spacing = 18, Children = { Ui.PageTitle("My orders"), state, body } } };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        body.Clear(); state.Text = "Loading orders…";
        try
        {
            var orders = await api.GetCommerceOrdersAsync();
            state.Text = orders.Count == 0 ? "No orders yet." : "";
            foreach (var order in orders)
            {
                var details = new VerticalStackLayout { Spacing = 7 };
                foreach (var line in order.Items)
                    details.Add(Ui.Body($"{line.Quantity} × {line.ProductName} · {line.VariantName}"));
                var card = Ui.Card(
                    Ui.Caption($"{order.Number} · {order.CreatedAtUtc:d}"),
                    Ui.SectionTitle($"{order.Total:0.00} {order.Currency}"),
                    Ui.Body(order.Status.ToString()),
                    details);
                if (order.Status == CommerceOrderStatus.PendingPayment && order.Payment is null)
                {
                    var transfer = Ui.Primary("Submit bank transfer");
                    transfer.Clicked += async (_, _) => await CreatePaymentAsync(
                        order.Id, CommercePaymentMethod.BankTransfer, transfer);
                    var delivery = Ui.Secondary("Cash on delivery");
                    delivery.Clicked += async (_, _) => await CreatePaymentAsync(
                        order.Id, CommercePaymentMethod.CashOnDelivery, delivery);
                    card.Add(transfer);
                    card.Add(delivery);
                }
                else if (order.Payment is { } payment)
                {
                    card.Add(Ui.Caption($"Payment: {payment.Method} · {payment.Status}"));
                }
                if (order.Shipment is { } shipment)
                    card.Add(Ui.Caption($"Shipment: {shipment.ShippingCompanyName} · {shipment.TrackingNumber}"));
                if (order.Status == CommerceOrderStatus.Delivered)
                {
                    foreach (var item in order.Items.GroupBy(x => x.ProductId).Select(x => x.First()))
                    {
                        var review = Ui.Secondary($"Review {item.ProductName}");
                        review.Clicked += async (_, _) => await Navigation.PushAsync(
                            new CommerceReviewPage(api, item.ProductId, item.ProductName));
                        card.Add(review);
                    }
                }
                if (order.Status is CommerceOrderStatus.PendingPayment or CommerceOrderStatus.Paid)
                {
                    var cancel = Ui.Danger("Cancel order");
                    cancel.Clicked += async (_, _) =>
                    {
                        var reason = await DisplayPromptAsync(
                            "Cancel order",
                            "Enter a cancellation reason. Reserved stock is returned once.",
                            "Cancel order",
                            "Keep order",
                            maxLength: 500);
                        if (string.IsNullOrWhiteSpace(reason))
                            return;
                        cancel.IsEnabled = false;
                        try
                        {
                            await api.CancelCommerceOrderAsync(order.Id, reason.Trim());
                            OnAppearing();
                        }
                        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
                        {
                            cancel.IsEnabled = true;
                            await DisplayAlertAsync("Order not cancelled", Ui.Friendly(ex), "OK");
                        }
                    };
                    card.Add(cancel);
                }
                body.Add(card);
            }
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
    }

    private async Task CreatePaymentAsync(
        Guid orderId,
        CommercePaymentMethod method,
        Button button)
    {
        button.IsEnabled = false;
        try
        {
            await api.CreateCommercePaymentAsync(orderId, method);
            await DisplayAlertAsync("Payment submitted", "The payment instruction is awaiting verification.", "OK");
            OnAppearing();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { await DisplayAlertAsync("Payment not submitted", Ui.Friendly(ex), "OK"); }
        finally { button.IsEnabled = true; }
    }
}

public sealed class CommerceReviewPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly int productId;
    private readonly Entry title = Ui.Entry("Review title");
    private readonly Editor content = Ui.Editor("Share your experience");
    private readonly Label state = Ui.StateLabel();

    public CommerceReviewPage(DiveHubApiClient api, int productId, string productName)
    {
        this.api = api;
        this.productId = productId;
        Title = "Product review";
        Ui.ApplyPage(this);
        var submit = Ui.Primary("Submit for moderation");
        submit.Clicked += async (_, _) => await SubmitAsync(submit);
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = new Thickness(Ui.PagePadding, 18, Ui.PagePadding, 40), Spacing = 18, Children = { Ui.PageTitle(productName), Ui.Caption("Reviews are published after moderation."), Ui.Field("Title", title), Ui.Field("Review", content), state, submit } } };
    }

    private async Task SubmitAsync(Button button)
    {
        if ((title.Text?.Trim().Length ?? 0) < 2 || (content.Text?.Trim().Length ?? 0) < 10)
        { state.TextColor = Theme.Danger; state.Text = "Enter a title and a review of at least 10 characters."; return; }
        button.IsEnabled = false;
        try
        {
            await api.CreateProductReviewAsync(productId, title.Text!.Trim(), content.Text!.Trim());
            await DisplayAlertAsync("Review submitted", "Your review is awaiting moderation.", "OK");
            await Navigation.PopAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
        finally { button.IsEnabled = true; }
    }
}

public sealed class CommerceSupportPage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly VerticalStackLayout body = new() { Spacing = 16 };
    private readonly Entry subject = Ui.Entry("Subject");
    private readonly Editor message = Ui.Editor("How can we help?");
    private readonly Label state = Ui.StateLabel();

    public CommerceSupportPage(DiveHubApiClient api)
    {
        this.api = api;
        Title = "Store support";
        Ui.ApplyPage(this);
        var send = Ui.Primary("Send message");
        send.Clicked += async (_, _) => await CreateAsync(send);
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 18, Ui.PagePadding, 40),
                Spacing = 18,
                Children =
                {
                    Ui.PageTitle("Store support"),
                    Ui.Card(Ui.Field("Subject", subject), Ui.Field("Message", message), send),
                    state, body
                }
            }
        };
    }

    protected override async void OnAppearing() { base.OnAppearing(); await LoadAsync(); }

    private async Task LoadAsync()
    {
        body.Clear(); state.Text = "Loading conversations…";
        try
        {
            var threads = await api.GetSupportThreadsAsync();
            state.Text = threads.Count == 0 ? "No support conversations." : "";
            foreach (var thread in threads)
            {
                var messages = new VerticalStackLayout { Spacing = 8 };
                foreach (var item in thread.Messages)
                    messages.Add(Ui.Body($"{(item.IsAdminReply ? "Dive Hub" : "You")}: {item.Content}"));
                var card = Ui.Card(Ui.SectionTitle(thread.Subject), Ui.Caption(thread.Status.ToString()), messages);
                if (thread.Status != CustomerSupportStatus.Resolved)
                {
                    var reply = Ui.Secondary("Reply");
                    reply.Clicked += async (_, _) =>
                    {
                        var value = await DisplayPromptAsync("Reply", thread.Subject, "Send", "Cancel", "Message", 5000, Keyboard.Default);
                        if (string.IsNullOrWhiteSpace(value)) return;
                        try { await api.ReplySupportAsync(thread.Id, value.Trim()); await LoadAsync(); }
                        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException) { await DisplayAlertAsync("Reply not sent", Ui.Friendly(ex), "OK"); }
                    };
                    card.Add(reply);
                }
                body.Add(card);
            }
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
    }

    private async Task CreateAsync(Button button)
    {
        if (string.IsNullOrWhiteSpace(subject.Text) || string.IsNullOrWhiteSpace(message.Text))
        { state.TextColor = Theme.Danger; state.Text = "Enter a subject and message."; return; }
        button.IsEnabled = false;
        try
        {
            await api.CreateSupportThreadAsync(subject.Text.Trim(), message.Text.Trim());
            subject.Text = message.Text = "";
            await LoadAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
        finally { button.IsEnabled = true; }
    }
}

public sealed class AdminCommercePage : ContentPage
{
    private readonly DiveHubApiClient api;
    private readonly VerticalStackLayout body = new() { Spacing = 16 };
    private readonly Label state = Ui.StateLabel();

    public AdminCommercePage(DiveHubApiClient api)
    {
        this.api = api;
        Title = "Commerce";
        Ui.ApplyPage(this);
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = new Thickness(Ui.PagePadding, 18, Ui.PagePadding, 40), Spacing = 18, Children = { Ui.PageTitle("Commerce overview"), state, body } } };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing(); body.Clear(); state.Text = "Loading commerce…";
        try
        {
            var dashboard = await api.GetCommerceDashboardAsync();
            var orders = await api.GetAdminCommerceOrdersAsync();
            state.Text = "";
            body.Add(Ui.Card(
                Ui.SectionTitle($"{dashboard.OrderCount} orders"),
                Ui.Body($"Low stock variants: {dashboard.LowStockVariantCount}"),
                Ui.Body($"Pending reviews: {dashboard.PendingReviewCount}"),
                Ui.Body($"Open support conversations: {dashboard.OpenSupportCount}")));
            foreach (var order in orders.Take(30))
                body.Add(Ui.Card(Ui.Caption(order.Number), Ui.SectionTitle($"{order.Total:0.00} {order.Currency}"), Ui.Body(order.Status.ToString())));
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        { state.TextColor = Theme.Danger; state.Text = Ui.Friendly(ex); }
    }
}
