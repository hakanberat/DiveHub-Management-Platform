using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DiveHub.Application;

namespace DiveHub.Web.Services;

public sealed class CommerceApiClient(HttpClient client)
{
    public Task<CommercePage<CommerceProductItem>?> GetProductsAsync(
        string query,
        bool admin = false,
        string? token = null,
        CancellationToken ct = default) => GetAsync<CommercePage<CommerceProductItem>>(
            $"api/{(admin ? "admin" : "public")}/commerce/products{query}",
            token,
            null,
            ct);

    public Task<CommerceProductItem?> GetProductAsync(
        string idOrSlug,
        bool admin = false,
        string? token = null,
        CancellationToken ct = default) => GetAsync<CommerceProductItem>(
            $"api/{(admin ? "admin" : "public")}/commerce/products/{Uri.EscapeDataString(idOrSlug)}",
            token,
            null,
            ct);

    public Task<ShoppingCartItemDto?> GetCartAsync(
        Guid cartKey,
        string? token,
        CancellationToken ct = default) => GetAsync<ShoppingCartItemDto>(
            "api/commerce/cart",
            token,
            cartKey,
            ct);

    public Task<IReadOnlyList<CustomerAddressItem>?> GetAddressesAsync(
        string token,
        CancellationToken ct = default) => GetAsync<IReadOnlyList<CustomerAddressItem>>(
            "api/customer/commerce/addresses", token, null, ct);

    public Task<IReadOnlyList<CommerceOrderItemDto>?> GetOrdersAsync(
        string token,
        bool admin = false,
        CancellationToken ct = default) => GetAsync<IReadOnlyList<CommerceOrderItemDto>>(
            $"api/{(admin ? "admin" : "customer")}/commerce/orders",
            token,
            null,
            ct);

    public Task<IReadOnlyList<WishlistProductItem>?> GetWishlistAsync(
        string token,
        CancellationToken ct = default) => GetAsync<IReadOnlyList<WishlistProductItem>>(
            "api/customer/commerce/wishlist", token, null, ct);

    public Task<IReadOnlyList<SupportThreadItem>?> GetSupportAsync(
        string token,
        bool admin = false,
        CancellationToken ct = default) => GetAsync<IReadOnlyList<SupportThreadItem>>(
            $"api/{(admin ? "admin" : "customer")}/commerce/support",
            token,
            null,
            ct);

    public Task<IReadOnlyList<ProductReviewItem>?> GetReviewsAsync(
        string token,
        bool admin = false,
        CancellationToken ct = default) => GetAsync<IReadOnlyList<ProductReviewItem>>(
            $"api/{(admin ? "admin" : "customer")}/commerce/reviews",
            token,
            null,
            ct);

    public Task<CommerceDashboardItem?> GetDashboardAsync(
        string token,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        CancellationToken ct = default) => GetAsync<CommerceDashboardItem>(
            BuildDashboardPath(fromUtc, toUtc), token, null, ct);

    public Task<IReadOnlyList<CommerceLookupItem>?> GetLookupsAsync(
        string kind,
        string? token = null,
        bool admin = false,
        CancellationToken ct = default) => GetAsync<IReadOnlyList<CommerceLookupItem>>(
            $"api/{(admin ? "admin" : "public")}/commerce/{Uri.EscapeDataString(kind)}",
            token,
            null,
            ct);

    public Task<IReadOnlyList<PromotionItem>?> GetPromotionsAsync(
        string? token = null,
        bool admin = false,
        CancellationToken ct = default) => GetAsync<IReadOnlyList<PromotionItem>>(
            $"api/{(admin ? "admin" : "public")}/commerce/promotions",
            token,
            null,
            ct);

    public Task<IReadOnlyList<ShippingCompanyItem>?> GetShippingCompaniesAsync(
        string? token = null,
        bool admin = false,
        CancellationToken ct = default) => GetAsync<IReadOnlyList<ShippingCompanyItem>>(
            $"api/{(admin ? "admin" : "public")}/commerce/shipping-companies",
            token,
            null,
            ct);

    public Task<IReadOnlyList<InventoryMovementItem>?> GetInventoryAsync(
        string token,
        CancellationToken ct = default) => GetAsync<IReadOnlyList<InventoryMovementItem>>(
            "api/admin/commerce/inventory?pageSize=200",
            token,
            null,
            ct);

    private static string BuildDashboardPath(DateTime? fromUtc, DateTime? toUtc)
    {
        var parameters = new List<string>(2);
        if (fromUtc.HasValue)
            parameters.Add($"fromUtc={Uri.EscapeDataString(fromUtc.Value.ToString("O"))}");
        if (toUtc.HasValue)
            parameters.Add($"toUtc={Uri.EscapeDataString(toUtc.Value.ToString("O"))}");
        return parameters.Count == 0
            ? "api/admin/commerce/dashboard"
            : $"api/admin/commerce/dashboard?{string.Join('&', parameters)}";
    }

    public async Task<HttpStatusCode> UploadProductImageAsync(
        int productId,
        Stream stream,
        string fileName,
        string contentType,
        string altText,
        bool isPrimary,
        string token,
        CancellationToken ct = default)
    {
        using var request = CreateRequest(
            HttpMethod.Post,
            $"api/admin/commerce/products/{productId}/images",
            token,
            null);
        using var form = new MultipartFormDataContent();
        using var content = new StreamContent(stream);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(content, "Photo", fileName);
        form.Add(new StringContent(altText), "AltText");
        form.Add(new StringContent(isPrimary.ToString()), "IsPrimary");
        request.Content = form;
        using var response = await client.SendAsync(request, ct);
        return response.StatusCode;
    }

    public async Task<HttpStatusCode> SendAsync<T>(
        HttpMethod method,
        string path,
        T? body,
        string? token,
        Guid? cartKey,
        CancellationToken ct = default)
    {
        using var request = CreateRequest(method, path, token, cartKey);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        using var response = await client.SendAsync(request, ct);
        return response.StatusCode;
    }

    public async Task<byte[]?> GetImageAsync(
        int productId,
        long imageId,
        CancellationToken ct = default)
    {
        using var response = await client.GetAsync(
            $"api/public/commerce/products/{productId}/images/{imageId}/file",
            ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadAsByteArrayAsync(ct)
            : null;
    }

    private async Task<T?> GetAsync<T>(
        string path,
        string? token,
        Guid? cartKey,
        CancellationToken ct)
    {
        using var request = CreateRequest(HttpMethod.Get, path, token, cartKey);
        using var response = await client.SendAsync(request, ct);

        if (response.StatusCode == HttpStatusCode.NotFound)
            return default;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct);
    }

    private static HttpRequestMessage CreateRequest(
        HttpMethod method,
        string path,
        string? token,
        Guid? cartKey)
    {
        var request = new HttpRequestMessage(method, path);
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer", token);
        }

        if (cartKey is Guid key)
            request.Headers.Add("X-Cart-Key", key.ToString("D"));

        return request;
    }
}
