using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DiveHub.Application;
using DiveHub.Domain;

namespace DiveHub.Mobile;

public sealed class DiveHubApiClient(SessionService session)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim initializeLock = new(1, 1);
    private HttpClient? http;

    public async Task<Uri> GetBaseUriAsync() => (await GetHttpAsync()).BaseAddress!;

    public async Task<AuthTokenResponse> LoginAsync(string email, string password)
    {
        var response = await SendAsync(
            HttpMethod.Post,
            "/api/auth/login",
            new { Email = email.Trim(), Password = password },
            authenticated: false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            throw new ApiException("Email or password is incorrect.", 401);
        }
        return await ReadAsync<AuthTokenResponse>(response);
    }

    public async Task RegisterAsync(string fullName, string email, string password)
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            "/api/auth/register",
            new { FullName = fullName.Trim(), Email = email.Trim(), Password = password },
            authenticated: false);
        await EnsureSuccessAsync(response);
    }

    public async Task<CurrentUser> GetMeAsync() =>
        await ReadAsync<CurrentUser>(await SendAsync(HttpMethod.Get, "/api/auth/me"));

    public async Task<List<DiveLogEntryDto>> GetDiveLogEntriesAsync(string? search = null)
    {
        var url = "/api/customer/logbook?pageSize=100";
        if (!string.IsNullOrWhiteSpace(search))
            url += "&search=" + Uri.EscapeDataString(search.Trim());
        return await ReadAsync<List<DiveLogEntryDto>>(await SendAsync(HttpMethod.Get, url));
    }

    public async Task<DiveLogbookStats> GetDiveLogbookStatsAsync() =>
        await ReadAsync<DiveLogbookStats>(await SendAsync(HttpMethod.Get, "/api/customer/logbook/stats"));

    public async Task<DiveLogEntryDto> GetDiveLogEntryAsync(long id) =>
        await ReadAsync<DiveLogEntryDto>(await SendAsync(HttpMethod.Get, $"/api/customer/logbook/{id}"));

    public async Task<DiveLogEntryDto> CreateDiveLogEntryAsync(SaveDiveLogEntryRequest request) =>
        await ReadAsync<DiveLogEntryDto>(await SendAsync(HttpMethod.Post, "/api/customer/logbook", request));

    public async Task<DiveLogEntryDto> UpdateDiveLogEntryAsync(long id, SaveDiveLogEntryRequest request) =>
        await ReadAsync<DiveLogEntryDto>(await SendAsync(HttpMethod.Put, $"/api/customer/logbook/{id}", request));

    public async Task DeleteDiveLogEntryAsync(long id, byte[] rowVersion)
    {
        using var response = await SendAsync(
            HttpMethod.Delete,
            $"/api/customer/logbook/{id}",
            new DeleteDiveLogEntryRequest(rowVersion));
        await EnsureSuccessAsync(response);
    }

    public async Task<SiteSettings> GetSiteAsync() =>
        await ReadAsync<SiteSettings>(await SendAsync(HttpMethod.Get, "/api/public/site", authenticated: false));

    public async Task<List<DiveSite>> GetDiveSitesAsync() =>
        await ReadAsync<List<DiveSite>>(await SendAsync(HttpMethod.Get, "/api/public/dive-sites", authenticated: false));

    public async Task<List<BookableActivity>> GetActivitiesAsync() =>
        await ReadAsync<List<BookableActivity>>(await SendAsync(HttpMethod.Get, "/api/public/bookable-activities", authenticated: false));

    public async Task<List<InstructorItem>> GetPublicInstructorsAsync() =>
        await ReadAsync<List<InstructorItem>>(await SendAsync(HttpMethod.Get, "/api/public/instructors", authenticated: false));

    public async Task<CommercePage<CommerceProductItem>> GetStoreProductsAsync(
        string? search = null,
        int? categoryId = null,
        int? brandId = null,
        int? collectionId = null,
        int page = 1,
        int pageSize = 20)
    {
        var parts = new List<string> { $"page={page}", $"pageSize={pageSize}" };
        if (!string.IsNullOrWhiteSpace(search))
            parts.Add($"search={Uri.EscapeDataString(search.Trim())}");
        if (categoryId.HasValue)
            parts.Add($"categoryId={categoryId.Value}");
        if (brandId.HasValue)
            parts.Add($"brandId={brandId.Value}");
        if (collectionId.HasValue)
            parts.Add($"collectionId={collectionId.Value}");
        var query = "?" + string.Join("&", parts);
        return await ReadAsync<CommercePage<CommerceProductItem>>(
            await SendAsync(HttpMethod.Get, $"/api/public/commerce/products{query}", authenticated: false));
    }

    public async Task<CommerceProductItem> GetStoreProductAsync(string idOrSlug) =>
        await ReadAsync<CommerceProductItem>(await SendAsync(
            HttpMethod.Get,
            $"/api/public/commerce/products/{Uri.EscapeDataString(idOrSlug)}",
            authenticated: false));

    public async Task<List<CommerceLookupItem>> GetCommerceLookupsAsync(string kind) =>
        await ReadAsync<List<CommerceLookupItem>>(await SendAsync(
            HttpMethod.Get,
            $"/api/public/commerce/{Uri.EscapeDataString(kind)}",
            authenticated: false));

    public async Task<List<ProductReviewItem>> GetProductReviewsAsync(int productId) =>
        await ReadAsync<List<ProductReviewItem>>(await SendAsync(
            HttpMethod.Get,
            $"/api/public/commerce/products/{productId}/reviews",
            authenticated: false));

    public async Task<List<WishlistProductItem>> GetWishlistAsync() =>
        await ReadAsync<List<WishlistProductItem>>(
            await SendAsync(HttpMethod.Get, "/api/customer/commerce/wishlist"));

    public async Task AddWishlistAsync(int productId)
    {
        using var response = await SendAsync(
            HttpMethod.Post, $"/api/customer/commerce/wishlist/{productId}");
        await EnsureSuccessAsync(response);
    }

    public async Task RemoveWishlistAsync(int productId)
    {
        using var response = await SendAsync(
            HttpMethod.Delete, $"/api/customer/commerce/wishlist/{productId}");
        await EnsureSuccessAsync(response);
    }

    public async Task CreateProductReviewAsync(int productId, string title, string content)
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            "/api/customer/commerce/reviews",
            new SaveReviewRequest(productId, title, content));
        await EnsureSuccessAsync(response);
    }

    public async Task<ShoppingCartItemDto> GetCartAsync() =>
        await ReadAsync<ShoppingCartItemDto>(
            await SendCommerceAsync(HttpMethod.Get, "/api/commerce/cart", requireAuthentication: false));

    public async Task MergeCartAsync()
    {
        using var response = await SendCommerceAsync(
            HttpMethod.Post,
            "/api/customer/commerce/cart/merge",
            requireAuthentication: true);
        await EnsureSuccessAsync(response);
    }

    public async Task<ShoppingCartItemDto> AddCartItemAsync(int variantId, int quantity) =>
        await ReadAsync<ShoppingCartItemDto>(await SendCommerceAsync(
            HttpMethod.Post,
            "/api/commerce/cart/items",
            new AddCartItemRequest(variantId, quantity),
            requireAuthentication: false));

    public async Task<ShoppingCartItemDto> UpdateCartItemAsync(long lineId, int quantity, long version) =>
        await ReadAsync<ShoppingCartItemDto>(await SendCommerceAsync(
            HttpMethod.Put,
            $"/api/commerce/cart/items/{lineId}",
            new UpdateCartItemRequest(quantity, version),
            requireAuthentication: false));

    public async Task<ShoppingCartItemDto> RemoveCartItemAsync(long lineId, long version) =>
        await ReadAsync<ShoppingCartItemDto>(await SendCommerceAsync(
            HttpMethod.Delete,
            $"/api/commerce/cart/items/{lineId}?expectedCartVersion={version}",
            requireAuthentication: false));

    public async Task<ShoppingCartItemDto> MoveCartItemToWishlistAsync(
        long lineId,
        long version) =>
        await ReadAsync<ShoppingCartItemDto>(await SendCommerceAsync(
            HttpMethod.Post,
            $"/api/customer/commerce/cart/items/{lineId}/move-to-wishlist?expectedCartVersion={version}",
            requireAuthentication: true));

    public async Task<List<CustomerAddressItem>> GetAddressesAsync() =>
        await ReadAsync<List<CustomerAddressItem>>(
            await SendAsync(HttpMethod.Get, "/api/customer/commerce/addresses"));

    public async Task<int> SaveAddressAsync(SaveAddressRequest request)
    {
        using var response = await SendAsync(HttpMethod.Post, "/api/customer/commerce/addresses", request);
        await EnsureSuccessAsync(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetInt32();
    }

    public async Task<CommerceOrderItemDto> CheckoutAsync(
        Guid idempotencyKey,
        long cartVersion,
        int addressId) =>
        await ReadAsync<CommerceOrderItemDto>(await SendCommerceAsync(
            HttpMethod.Post,
            "/api/customer/commerce/checkout",
            new CheckoutRequest(idempotencyKey, cartVersion, addressId),
            requireAuthentication: true));

    public async Task<List<CommerceOrderItemDto>> GetCommerceOrdersAsync() =>
        await ReadAsync<List<CommerceOrderItemDto>>(
            await SendAsync(HttpMethod.Get, "/api/customer/commerce/orders"));

    public async Task CancelCommerceOrderAsync(Guid orderId, string reason)
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            $"/api/customer/commerce/orders/{orderId}/cancel",
            new CancelCommerceOrderRequest(reason));
        await EnsureSuccessAsync(response);
    }

    public async Task<PaymentItem> CreateCommercePaymentAsync(
        Guid orderId,
        CommercePaymentMethod method) =>
        await ReadAsync<PaymentItem>(await SendAsync(
            HttpMethod.Post,
            $"/api/customer/commerce/orders/{orderId}/payments",
            new CreatePaymentRequest(method, null)));

    public async Task<List<SupportThreadItem>> GetSupportThreadsAsync() =>
        await ReadAsync<List<SupportThreadItem>>(
            await SendAsync(HttpMethod.Get, "/api/customer/commerce/support"));

    public async Task CreateSupportThreadAsync(string subject, string message)
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            "/api/customer/commerce/support",
            new CreateSupportThreadRequest(subject, message));
        await EnsureSuccessAsync(response);
    }

    public async Task ReplySupportAsync(Guid threadId, string message)
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            $"/api/customer/commerce/support/{threadId}/messages",
            new AddSupportMessageRequest(message));
        await EnsureSuccessAsync(response);
    }

    public async Task<CommerceDashboardItem> GetCommerceDashboardAsync() =>
        await ReadAsync<CommerceDashboardItem>(
            await SendAsync(HttpMethod.Get, "/api/admin/commerce/dashboard"));

    public async Task<List<CommerceOrderItemDto>> GetAdminCommerceOrdersAsync() =>
        await ReadAsync<List<CommerceOrderItemDto>>(
            await SendAsync(HttpMethod.Get, "/api/admin/commerce/orders"));

    public async Task<InstructorPhotoDto?> GetInstructorPhotoAsync(int id)
    {
        using var response = await SendAsync(HttpMethod.Get, $"/api/public/instructors/{id}/photo", authenticated: false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        await EnsureSuccessAsync(response);
        return await response.Content.ReadFromJsonAsync<InstructorPhotoDto>(Json);
    }

    public async Task<List<ActivityPhotoDto>> GetActivityPhotosAsync(int id) =>
        await ReadAsync<List<ActivityPhotoDto>>(await SendAsync(HttpMethod.Get, $"/api/public/activities/{id}/photos", authenticated: false));

    public async Task<List<DiveSitePhotoDto>> GetDiveSitePhotosAsync(int id) =>
        await ReadAsync<List<DiveSitePhotoDto>>(await SendAsync(HttpMethod.Get, $"/api/public/dive-sites/{id}/photos", authenticated: false));

    public async Task<List<ReservationDto>> GetMyReservationsAsync() =>
        await ReadAsync<List<ReservationDto>>(await SendAsync(HttpMethod.Get, "/api/reservations/mine"));

    public async Task<List<ReservationDto>> GetAdminReservationsAsync() =>
        await ReadAsync<List<ReservationDto>>(await SendAsync(HttpMethod.Get, "/api/admin/reservations"));

    public async Task CreateReservationAsync(CreateBookingRequest request)
    {
        using var response = await SendAsync(HttpMethod.Post, "/api/reservations", request);
        await EnsureSuccessAsync(response);
    }

    public async Task<List<NotificationDto>> GetNotificationsAsync() =>
        await ReadAsync<List<NotificationDto>>(await SendAsync(HttpMethod.Get, "/api/customer/notifications"));

    public async Task MarkNotificationReadAsync(long id)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/api/customer/notifications/{id}/read", new { });
        await EnsureSuccessAsync(response);
    }

    public async Task<List<BoatItem>> GetBoatsAsync() =>
        await ReadAsync<List<BoatItem>>(await SendAsync(HttpMethod.Get, "/api/admin/operations/boats"));

    public async Task<List<InstructorItem>> GetInstructorsAsync() =>
        await ReadAsync<List<InstructorItem>>(await SendAsync(HttpMethod.Get, "/api/admin/operations/instructors"));

    public async Task ConfirmAsync(long id, int instructorId, int? boatId)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/api/admin/reservations/{id}/confirm", new
        {
            InstructorId = instructorId,
            BoatId = boatId
        });
        await EnsureSuccessAsync(response);
    }

    public async Task RejectAsync(long id, string reason) =>
        await SendStatusActionAsync($"/api/admin/reservations/{id}/reject", reason);

    public async Task CancelAsync(long id, string reason) =>
        await SendStatusActionAsync($"/api/admin/reservations/{id}/cancel", reason);

    public async Task<List<ActivityCatalogItem>> GetAdminActivitiesAsync() =>
        await ReadAsync<List<ActivityCatalogItem>>(await SendAsync(HttpMethod.Get, "/api/admin/catalog/activities"));

    public async Task<ActivityCatalogItem> SaveActivityAsync(
        int? id,
        SaveActivityCatalogRequest request)
    {
        var method = id.HasValue ? HttpMethod.Put : HttpMethod.Post;
        var url = id.HasValue
            ? $"/api/admin/catalog/activities/{id.Value}"
            : "/api/admin/catalog/activities";
        return await ReadAsync<ActivityCatalogItem>(await SendAsync(method, url, request));
    }

    public async Task<ActivityCatalogItem> SetActivityPublicationAsync(int id, bool isPublished) =>
        await ReadAsync<ActivityCatalogItem>(await SendAsync(
            HttpMethod.Patch,
            $"/api/admin/catalog/activities/{id}/publication",
            new { IsPublished = isPublished }));

    public async Task<List<ActivityPhotoDto>> GetAdminActivityPhotosAsync(int id) =>
        await ReadAsync<List<ActivityPhotoDto>>(await SendAsync(HttpMethod.Get, $"/api/admin/activities/{id}/photos"));

    public async Task UploadActivityPhotoAsync(
        int activityId,
        FileResult file,
        string altText)
    {
        var client = await GetHttpAsync();
        using var request = await NewRequestAsync(HttpMethod.Post, $"/api/admin/activities/{activityId}/photos", true);
        await using var stream = await file.OpenReadAsync();
        using var form = new MultipartFormDataContent();
        using var content = new StreamContent(stream);
        content.Headers.ContentType = new MediaTypeHeaderValue(file.ContentType ?? "application/octet-stream");
        form.Add(content, "Photo", file.FileName);
        form.Add(new StringContent(altText), "AltText");
        request.Content = form;
        using var response = await SendTransportAsync(client, request);
        await HandleAuthAsync(response);
        await EnsureSuccessAsync(response);
    }

    public async Task DeleteActivityPhotoAsync(int activityId, long photoId)
    {
        using var response = await SendAsync(HttpMethod.Delete, $"/api/admin/activities/{activityId}/photos/{photoId}");
        await EnsureSuccessAsync(response);
    }

    public async Task RegisterDeviceAsync(string installationId, string token)
    {
        using var response = await SendAsync(HttpMethod.Put, "/api/devices/current", new
        {
            InstallationId = installationId,
            Token = token,
            Platform = "Android"
        });
        await EnsureSuccessAsync(response);
    }

    public async Task UnregisterDeviceAsync(string installationId)
    {
        using var response = await SendAsync(HttpMethod.Delete, "/api/devices/current", new
        {
            InstallationId = installationId
        });
        await EnsureSuccessAsync(response);
    }

    public async Task<string> AbsoluteUrlAsync(string relative)
    {
        var baseUri = await GetBaseUriAsync();
        return new Uri(baseUri, relative).ToString();
    }

    private async Task SendStatusActionAsync(string url, string reason)
    {
        using var response = await SendAsync(HttpMethod.Post, url, new { Reason = reason });
        await EnsureSuccessAsync(response);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string url,
        object? body = null,
        bool authenticated = true)
    {
        var client = await GetHttpAsync();
        using var request = await NewRequestAsync(method, url, authenticated);

        if (body is not null)
            request.Content = JsonContent.Create(body, options: Json);

        var response = await SendTransportAsync(client, request);
        if (authenticated)
            await HandleAuthAsync(response);
        return response;
    }

    private async Task<HttpResponseMessage> SendCommerceAsync(
        HttpMethod method,
        string url,
        object? body = null,
        bool requireAuthentication = false)
    {
        var client = await GetHttpAsync();
        var token = await session.GetTokenAsync();
        if (requireAuthentication && string.IsNullOrWhiteSpace(token))
            throw new SessionExpiredException();

        using var request = new HttpRequestMessage(method, url);
        request.Headers.Add("X-Cart-Key", (await session.GetCartKeyAsync()).ToString("D"));
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: Json);

        var response = await SendTransportAsync(client, request);
        if (!string.IsNullOrWhiteSpace(token))
            await HandleAuthAsync(response);
        return response;
    }

    private async Task<HttpRequestMessage> NewRequestAsync(
        HttpMethod method,
        string url,
        bool authenticated)
    {
        var request = new HttpRequestMessage(method, url);

        if (authenticated)
        {
            var token = await session.GetTokenAsync();
            if (string.IsNullOrWhiteSpace(token))
                throw new SessionExpiredException();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private static async Task<HttpResponseMessage> SendTransportAsync(
        HttpClient client,
        HttpRequestMessage request)
    {
        try
        {
            return await client.SendAsync(request);
        }
        catch (WebException ex)
        {
            // AndroidMessageHandler can surface transport failures as WebException
            // instead of the HttpRequestException used by the rest of HttpClient.
            throw new HttpRequestException("The API request could not be completed.", ex);
        }
    }

    private async Task<HttpClient> GetHttpAsync()
    {
        if (http is not null)
            return http;

        await initializeLock.WaitAsync();
        try
        {
            if (http is not null)
                return http;

            await using var stream = await FileSystem.OpenAppPackageFileAsync("appsettings.json");
            var config = await JsonSerializer.DeserializeAsync<ApiConfiguration>(stream, Json)
                ?? throw new InvalidOperationException("Mobile API configuration is missing.");
            http = new HttpClient
            {
                BaseAddress = config.GetBaseUri(),
                Timeout = TimeSpan.FromSeconds(30)
            };
            return http;
        }
        finally
        {
            initializeLock.Release();
        }
    }

    private async Task HandleAuthAsync(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.Unauthorized)
            return;

        await session.ClearAsync();
        response.Dispose();
        MainThread.BeginInvokeOnMainThread(async () => await App.ResetAsync());
        throw new SessionExpiredException();
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        using (response)
        {
            await EnsureSuccessAsync(response);
            return await response.Content.ReadFromJsonAsync<T>(Json)
                ?? throw new ApiException("The server returned an empty response.");
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;

        var message = "The operation could not be completed.";
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (json.RootElement.TryGetProperty("error", out var error))
                message = error.GetString() ?? message;
            else if (json.RootElement.TryGetProperty("title", out var title))
                message = title.GetString() ?? message;
        }
        catch (JsonException)
        {
        }

        throw new ApiException(message, (int)response.StatusCode);
    }
}
