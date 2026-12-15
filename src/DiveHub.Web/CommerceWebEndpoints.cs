using System.Globalization;
using System.Net;
using DiveHub.Application;
using DiveHub.Domain;
using DiveHub.Web.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace DiveHub.Web;

public static class CommerceWebEndpoints
{
    private const string WebScheme = "DiveHubWeb";

    public static IEndpointRouteBuilder MapCommerceWebEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/store/products/{productId:int}/images/{imageId:long}", ImageAsync);

        var cart = app.MapGroup("/store/cart");
        cart.MapPost("/add", AddCartAsync);
        cart.MapPost("/update", UpdateCartAsync);
        cart.MapPost("/remove", RemoveCartAsync);

        var customer = app.MapGroup("/store/account")
            .RequireAuthorization("CustomerOnly");
        customer.MapPost("/addresses", SaveAddressAsync);
        customer.MapPost("/addresses/update", UpdateAddressAsync);
        customer.MapPost("/addresses/delete", DeleteAddressAsync);
        customer.MapPost("/checkout", CheckoutAsync);
        customer.MapPost("/orders/cancel", CancelOrderAsync);
        customer.MapPost("/payments", CreatePaymentAsync);
        customer.MapPost("/wishlist/add", AddWishlistAsync);
        customer.MapPost("/wishlist/remove", RemoveWishlistAsync);
        customer.MapPost("/wishlist/move", MoveWishlistAsync);
        customer.MapPost("/cart-to-wishlist", MoveCartToWishlistAsync);
        customer.MapPost("/support", CreateSupportAsync);
        customer.MapPost("/support/reply", ReplySupportAsync);
        customer.MapPost("/reviews", CreateReviewAsync);

        var admin = app.MapGroup("/admin/commerce/actions")
            .RequireAuthorization("AdminOnly");
        admin.MapPost("/order-status", ChangeOrderStatusAsync);
        admin.MapPost("/payment", VerifyPaymentAsync);
        admin.MapPost("/inventory", AdjustInventoryAsync);
        admin.MapPost("/review", ModerateReviewAsync);
        admin.MapPost("/support/reply", AdminReplySupportAsync);
        admin.MapPost("/support/status", ChangeSupportStatusAsync);
        admin.MapPost("/lookup", SaveLookupAsync);
        admin.MapPost("/attribute", SaveAttributeAsync);
        admin.MapPost("/collection", SaveCollectionAsync);
        admin.MapPost("/promotion", SavePromotionAsync);
        admin.MapPost("/product", SaveProductAsync);
        admin.MapPost("/shipping-company", SaveShippingCompanyAsync);
        admin.MapPost("/shipment", CreateShipmentAsync);
        admin.MapPost("/product-image", UploadProductImageAsync)
            .WithMetadata(
                new RequestSizeLimitAttribute(6_500_000),
                new RequestFormLimitsAttribute { MultipartBodyLengthLimit = 6_500_000 });
        admin.MapPost("/product-image/update", UpdateProductImageAsync);
        admin.MapPost("/product-image/delete", DeleteProductImageAsync);

        return app;
    }

    private static async Task<IResult> ImageAsync(
        int productId,
        long imageId,
        CommerceApiClient api,
        CancellationToken ct)
    {
        var bytes = await api.GetImageAsync(productId, imageId, ct);
        return bytes is null
            ? Results.NotFound()
            : Results.File(bytes, "image/webp");
    }

    private static async Task<IResult> AddCartAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        CommerceApiClient api,
        CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null ||
            !int.TryParse(form["VariantId"], out var variantId) ||
            !int.TryParse(form["Quantity"], out var quantity) ||
            variantId <= 0 || quantity is < 1 or > 99)
        {
            return Results.Redirect("/store?status=invalid");
        }

        var status = await api.SendAsync(
            HttpMethod.Post,
            "api/commerce/cart/items",
            new AddCartItemRequest(variantId, quantity),
            await TokenAsync(context),
            CommerceCartCookie.Get(context),
            ct);
        return RedirectByStatus(status, "/store/cart", "/store?status=cart-error");
    }

    private static async Task<IResult> UpdateCartAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        CommerceApiClient api,
        CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null ||
            !long.TryParse(form["LineId"], out var lineId) ||
            !int.TryParse(form["Quantity"], out var quantity) ||
            !long.TryParse(form["CartVersion"], out var version) ||
            lineId <= 0 || quantity is < 1 or > 99)
        {
            return Results.Redirect("/store/cart?status=invalid");
        }

        var status = await api.SendAsync(
            HttpMethod.Put,
            $"api/commerce/cart/items/{lineId}",
            new UpdateCartItemRequest(quantity, version),
            await TokenAsync(context),
            CommerceCartCookie.Get(context),
            ct);
        return RedirectByStatus(status, "/store/cart?status=updated", "/store/cart?status=conflict");
    }

    private static async Task<IResult> RemoveCartAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        CommerceApiClient api,
        CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null ||
            !long.TryParse(form["LineId"], out var lineId) ||
            !long.TryParse(form["CartVersion"], out var version) ||
            lineId <= 0)
        {
            return Results.Redirect("/store/cart?status=invalid");
        }

        var status = await api.SendAsync<object>(
            HttpMethod.Delete,
            $"api/commerce/cart/items/{lineId}?expectedCartVersion={version}",
            null,
            await TokenAsync(context),
            CommerceCartCookie.Get(context),
            ct);
        return RedirectByStatus(status, "/store/cart?status=removed", "/store/cart?status=conflict");
    }

    private static async Task<IResult> SaveAddressAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        CommerceApiClient api,
        CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null)
            return Results.BadRequest("Invalid security token.");

        var request = AddressRequest(form);

        var status = await api.SendAsync(
            HttpMethod.Post,
            "api/customer/commerce/addresses",
            request,
            await RequireTokenAsync(context),
            null,
            ct);
        var managementPage = form["ReturnTo"] == "addresses";
        return RedirectByStatus(
            status,
            managementPage ? "/store/addresses?status=saved" : "/store/checkout?status=address-saved",
            managementPage ? "/store/addresses?status=error" : "/store/checkout?status=address-error");
    }

    private static async Task<IResult> UpdateAddressAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        CommerceApiClient api,
        CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !int.TryParse(form["AddressId"], out var addressId) || addressId <= 0)
            return Results.Redirect("/store/addresses?status=invalid");

        var status = await api.SendAsync(
            HttpMethod.Put,
            $"api/customer/commerce/addresses/{addressId}",
            AddressRequest(form),
            await RequireTokenAsync(context),
            null,
            ct);
        return RedirectByStatus(status, "/store/addresses?status=updated", "/store/addresses?status=error");
    }

    private static async Task<IResult> DeleteAddressAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        CommerceApiClient api,
        CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !int.TryParse(form["AddressId"], out var addressId) || addressId <= 0)
            return Results.Redirect("/store/addresses?status=invalid");

        var status = await api.SendAsync<object>(
            HttpMethod.Delete,
            $"api/customer/commerce/addresses/{addressId}",
            null,
            await RequireTokenAsync(context),
            null,
            ct);
        return RedirectByStatus(status, "/store/addresses?status=deleted", "/store/addresses?status=error");
    }

    private static async Task<IResult> CheckoutAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        CommerceApiClient api,
        CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null ||
            !int.TryParse(form["AddressId"], out var addressId) ||
            !long.TryParse(form["CartVersion"], out var version) ||
            !Guid.TryParse(form["IdempotencyKey"], out var key) ||
            addressId <= 0 || key == Guid.Empty)
        {
            return Results.Redirect("/store/checkout?status=invalid");
        }

        var status = await api.SendAsync(
            HttpMethod.Post,
            "api/customer/commerce/checkout",
            new CheckoutRequest(key, version, addressId),
            await RequireTokenAsync(context),
            CommerceCartCookie.Get(context),
            ct);
        return RedirectByStatus(status, "/store/orders?status=created", "/store/checkout?status=conflict");
    }

    private static async Task<IResult> CancelOrderAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        CommerceApiClient api,
        CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null ||
            !Guid.TryParse(form["OrderId"], out var orderId) ||
            orderId == Guid.Empty ||
            string.IsNullOrWhiteSpace(form["Reason"]) ||
            form["Reason"].ToString().Length > 500)
        {
            return Results.Redirect("/store/orders?status=invalid");
        }

        var status = await api.SendAsync(
            HttpMethod.Post,
            $"api/customer/commerce/orders/{orderId}/cancel",
            new { reason = form["Reason"].ToString().Trim() },
            await RequireTokenAsync(context),
            null,
            ct);
        return RedirectByStatus(status, "/store/orders?status=cancelled", "/store/orders?status=conflict");
    }

    private static async Task<IResult> CreatePaymentAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        CommerceApiClient api,
        CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null ||
            !Guid.TryParse(form["OrderId"], out var orderId) ||
            !Enum.TryParse<CommercePaymentMethod>(form["Method"], out var method) ||
            method is not (CommercePaymentMethod.BankTransfer or CommercePaymentMethod.CashOnDelivery))
        {
            return Results.Redirect("/store/orders?status=payment-invalid");
        }

        var status = await api.SendAsync(
            HttpMethod.Post,
            $"api/customer/commerce/orders/{orderId}/payments",
            new CreatePaymentRequest(method, EmptyToNull(form["CustomerReference"])),
            await RequireTokenAsync(context),
            null,
            ct);
        return RedirectByStatus(status, "/store/orders?status=payment-submitted", "/store/orders?status=payment-error");
    }

    private static Task<IResult> AddWishlistAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct) =>
        WishlistAsync(context, antiforgery, api, HttpMethod.Post, false, ct);

    private static Task<IResult> RemoveWishlistAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct) =>
        WishlistAsync(context, antiforgery, api, HttpMethod.Delete, false, ct);

    private static Task<IResult> MoveWishlistAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct) =>
        WishlistAsync(context, antiforgery, api, HttpMethod.Post, true, ct);

    private static async Task<IResult> MoveCartToWishlistAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        CommerceApiClient api,
        CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !long.TryParse(form["LineId"], out var lineId) ||
            !long.TryParse(form["CartVersion"], out var version))
            return Results.Redirect("/store/cart?status=invalid");
        var status = await api.SendAsync<object>(
            HttpMethod.Post,
            $"api/customer/commerce/cart/items/{lineId}/move-to-wishlist?expectedCartVersion={version}",
            null,
            await RequireTokenAsync(context),
            CommerceCartCookie.Get(context),
            ct);
        return RedirectByStatus(status, "/store/cart?status=wishlisted", "/store/cart?status=conflict");
    }

    private static async Task<IResult> WishlistAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        CommerceApiClient api,
        HttpMethod method,
        bool move,
        CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !int.TryParse(form["ProductId"], out var productId) || productId <= 0)
            return Results.Redirect("/store/wishlist?status=invalid");

        var path = $"api/customer/commerce/wishlist/{productId}";
        Guid? cartKey = null;
        if (move)
        {
            if (!int.TryParse(form["VariantId"], out var variantId) || variantId <= 0)
                return Results.Redirect("/store/wishlist?status=invalid");
            path += $"/move-to-cart/{variantId}";
            cartKey = CommerceCartCookie.Get(context);
        }

        var status = await api.SendAsync<object>(
            method, path, null, await RequireTokenAsync(context), cartKey, ct);
        return RedirectByStatus(
            status,
            move ? "/store/cart" : "/store/wishlist?status=saved",
            "/store/wishlist?status=error");
    }

    private static async Task<IResult> CreateSupportAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        var subject = form?["Subject"].ToString().Trim() ?? "";
        var message = form?["Message"].ToString().Trim() ?? "";
        if (subject.Length is < 1 or > 180 || message.Length is < 1 or > 5000)
            return Results.Redirect("/store/support?status=invalid");

        var status = await api.SendAsync(
            HttpMethod.Post,
            "api/customer/commerce/support",
            new CreateSupportThreadRequest(subject, message),
            await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/store/support?status=created", "/store/support?status=error");
    }

    private static async Task<IResult> ReplySupportAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        var message = form?["Message"].ToString().Trim() ?? "";
        if (form is null || !Guid.TryParse(form["ThreadId"], out var id) || message.Length is < 1 or > 5000)
            return Results.Redirect("/store/support?status=invalid");

        var status = await api.SendAsync(
            HttpMethod.Post,
            $"api/customer/commerce/support/{id}/messages",
            new AddSupportMessageRequest(message),
            await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/store/support?status=replied", "/store/support?status=error");
    }

    private static async Task<IResult> CreateReviewAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        var title = form?["Title"].ToString().Trim() ?? "";
        var content = form?["Content"].ToString().Trim() ?? "";
        if (form is null || !int.TryParse(form["ProductId"], out var productId) ||
            title.Length is < 1 or > 160 || content.Length is < 1 or > 4000)
            return Results.Redirect("/store/orders?status=review-invalid");

        var status = await api.SendAsync(
            HttpMethod.Post,
            "api/customer/commerce/reviews",
            new SaveReviewRequest(productId, title, content),
            await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/store/orders?status=reviewed", "/store/orders?status=review-error");
    }

    private static async Task<IResult> ChangeOrderStatusAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !Guid.TryParse(form["OrderId"], out var id) ||
            !Enum.TryParse<CommerceOrderStatus>(form["Status"], out var statusValue))
            return Results.Redirect("/admin/commerce?status=invalid");

        var status = await api.SendAsync(
            HttpMethod.Post,
            $"api/admin/commerce/orders/{id}/status",
            new ChangeOrderStatusRequest(statusValue, EmptyToNull(form["Note"])),
            await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/admin/commerce?status=order-saved", "/admin/commerce?status=conflict");
    }

    private static async Task<IResult> VerifyPaymentAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !Guid.TryParse(form["PaymentId"], out var id) ||
            !bool.TryParse(form["Approved"], out var approved))
            return Results.Redirect("/admin/commerce?status=invalid");

        var status = await api.SendAsync(
            HttpMethod.Post,
            $"api/admin/commerce/payments/{id}/verify",
            new VerifyPaymentRequest(approved, EmptyToNull(form["ProviderReference"])),
            await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/admin/commerce?status=payment-saved", "/admin/commerce?status=conflict");
    }

    private static async Task<IResult> AdjustInventoryAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        var reason = form?["Reason"].ToString().Trim() ?? "";
        if (form is null || !int.TryParse(form["VariantId"], out var id) ||
            !int.TryParse(form["QuantityDelta"], out var delta) || delta == 0 ||
            reason.Length is < 1 or > 300)
            return Results.Redirect("/admin/commerce?status=invalid");

        var status = await api.SendAsync(
            HttpMethod.Post,
            $"api/admin/commerce/inventory/{id}/adjust",
            new AdjustInventoryRequest(delta, reason, Guid.NewGuid().ToString("N")),
            await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/admin/commerce?status=stock-saved", "/admin/commerce?status=conflict");
    }

    private static async Task<IResult> ModerateReviewAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !long.TryParse(form["ReviewId"], out var id) ||
            !Enum.TryParse<ProductReviewStatus>(form["Status"], out var value))
            return Results.Redirect("/admin/commerce?status=invalid");

        var status = await api.SendAsync(
            HttpMethod.Post,
            $"api/admin/commerce/reviews/{id}/moderate",
            new ModerateReviewRequest(value),
            await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/admin/commerce?status=review-saved", "/admin/commerce?status=conflict");
    }

    private static async Task<IResult> AdminReplySupportAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        var message = form?["Message"].ToString().Trim() ?? "";
        if (form is null || !Guid.TryParse(form["ThreadId"], out var id) || message.Length is < 1 or > 5000)
            return Results.Redirect("/admin/commerce?status=invalid");

        var status = await api.SendAsync(
            HttpMethod.Post,
            $"api/admin/commerce/support/{id}/messages",
            new AddSupportMessageRequest(message),
            await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/admin/commerce?status=support-replied", "/admin/commerce?status=error");
    }

    private static async Task<IResult> ChangeSupportStatusAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !Guid.TryParse(form["ThreadId"], out var id) ||
            !Enum.TryParse<CustomerSupportStatus>(form["Status"], out var value))
            return Results.Redirect("/admin/commerce?status=invalid");

        var status = await api.SendAsync(
            HttpMethod.Post,
            $"api/admin/commerce/support/{id}/status",
            new ChangeSupportStatusRequest(value),
            await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/admin/commerce?status=support-saved", "/admin/commerce?status=error");
    }

    private static async Task<IResult> SaveLookupAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        var kind = form?["Kind"].ToString();
        if (form is null || kind is not ("brands" or "vendors" or "categories") ||
            !TryNullableInt(form["Id"], out var id))
            return Results.Redirect("/admin/commerce/catalog?status=invalid");

        _ = int.TryParse(form["ParentId"], out var parentId);
        _ = int.TryParse(form["SortOrder"], out var sortOrder);
        var request = new SaveLookupRequest(
            form["Name"].ToString().Trim(),
            form["Slug"].ToString().Trim(),
            form["IsActive"] == "true",
            parentId > 0 ? parentId : null,
            sortOrder,
            EmptyToNull(form["Email"]),
            EmptyToNull(form["Phone"]));
        var path = $"api/admin/commerce/{kind}" + (id is int value ? $"/{value}" : "");
        var status = await api.SendAsync(
            id.HasValue ? HttpMethod.Put : HttpMethod.Post,
            path,
            request,
            await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/admin/commerce/catalog?status=lookup-saved", "/admin/commerce/catalog?status=error");
    }

    private static async Task<IResult> SaveAttributeAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !TryNullableInt(form["Id"], out var id))
            return Results.Redirect("/admin/commerce/catalog?status=invalid");
        _ = int.TryParse(form["CategoryId"], out var categoryId);
        var request = new SaveAttributeDefinitionRequest(
            form["Name"].ToString().Trim(),
            EmptyToNull(form["Unit"]),
            categoryId > 0 ? categoryId : null,
            form["IsFilterable"] == "true",
            form["IsSearchable"] == "true");
        var path = "api/admin/commerce/attributes" + (id is int value ? $"/{value}" : "");
        var status = await api.SendAsync(
            id.HasValue ? HttpMethod.Put : HttpMethod.Post,
            path,
            request,
            await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/admin/commerce/catalog?status=attribute-saved", "/admin/commerce/catalog?status=error");
    }

    private static async Task<IResult> SaveCollectionAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !TryNullableInt(form["Id"], out var id) ||
            !Enum.TryParse<CommerceCollectionKind>(form["Kind"], out var kind))
            return Results.Redirect("/admin/commerce/catalog?status=invalid");
        _ = int.TryParse(form["SortOrder"], out var sortOrder);
        var productIds = form["ProductIds"].ToString()
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(x => int.TryParse(x, out var value) ? value : 0)
            .Where(x => x > 0)
            .Distinct()
            .ToArray();
        var request = new SaveCollectionRequest(
            form["Name"].ToString().Trim(), form["Slug"].ToString().Trim(),
            form["Description"].ToString().Trim(), kind,
            form["IsActive"] == "true", sortOrder, productIds);
        var path = "api/admin/commerce/collections" + (id is int value ? $"/{value}" : "");
        var status = await api.SendAsync(
            id.HasValue ? HttpMethod.Put : HttpMethod.Post,
            path, request, await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/admin/commerce/catalog?status=collection-saved", "/admin/commerce/catalog?status=error");
    }

    private static async Task<IResult> SavePromotionAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !long.TryParse(form["Id"], out var rawId) && !string.IsNullOrWhiteSpace(form["Id"]) ||
            !decimal.TryParse(form["DiscountPercent"], NumberStyles.Number, CultureInfo.InvariantCulture, out var discount) ||
            !DateTime.TryParse(form["StartsAtUtc"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var starts) ||
            !DateTime.TryParse(form["EndsAtUtc"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var ends))
            return Results.Redirect("/admin/commerce/catalog?status=invalid");
        _ = int.TryParse(form["ProductId"], out var productId);
        _ = int.TryParse(form["VariantId"], out var variantId);
        var request = new SavePromotionRequest(
            form["Name"].ToString().Trim(), productId > 0 ? productId : null,
            variantId > 0 ? variantId : null, discount, starts, ends,
            form["IsActive"] == "true");
        long? id = rawId > 0 ? rawId : null;
        var path = "api/admin/commerce/promotions" + (id is long value ? $"/{value}" : "");
        var status = await api.SendAsync(
            id.HasValue ? HttpMethod.Put : HttpMethod.Post,
            path, request, await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/admin/commerce/catalog?status=promotion-saved", "/admin/commerce/catalog?status=error");
    }

    private static async Task<IResult> SaveProductAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !TryNullableInt(form["Id"], out var id) ||
            !int.TryParse(form["BrandId"], out var brandId) ||
            !int.TryParse(form["VendorId"], out var vendorId) ||
            !int.TryParse(form["CategoryId"], out var categoryId))
            return Results.Redirect("/admin/commerce/catalog?status=invalid");

        var variantNames = form["VariantName"];
        var variantIds = form["VariantId"];
        var skus = form["VariantSku"];
        var prices = form["VariantPrice"];
        var currencies = form["VariantCurrency"];
        var thresholds = form["VariantLowStock"];
        var activeIds = form["ActiveVariantId"].ToHashSet(StringComparer.Ordinal);
        var variants = new List<SaveProductVariantRequest>();
        for (var index = 0; index < variantNames.Count; index++)
        {
            if (string.IsNullOrWhiteSpace(variantNames[index]))
                continue;
            _ = int.TryParse(index < variantIds.Count ? variantIds[index] : null, out var variantId);
            if (!decimal.TryParse(index < prices.Count ? prices[index] : null,
                    NumberStyles.Number, CultureInfo.InvariantCulture, out var price) ||
                !int.TryParse(index < thresholds.Count ? thresholds[index] : null, out var threshold))
                return Results.Redirect("/admin/commerce/catalog?status=invalid");
            variants.Add(new SaveProductVariantRequest(
                variantId > 0 ? variantId : null,
                variantNames[index]!,
                index < skus.Count ? skus[index]! : "",
                price,
                index < currencies.Count ? currencies[index]! : "EUR",
                threshold,
                variantId <= 0 || activeIds.Contains(variantId.ToString(CultureInfo.InvariantCulture))));
        }

        if (variants.Count == 0)
            return Results.Redirect("/admin/commerce/catalog?status=invalid");

        var definitionIds = form["AttributeDefinitionId"];
        var attributeValues = form["AttributeValue"];
        var attributes = new List<SaveProductAttributeValueRequest>();
        for (var index = 0; index < definitionIds.Count; index++)
        {
            if (!int.TryParse(definitionIds[index], out var definitionId) ||
                definitionId <= 0 ||
                index >= attributeValues.Count ||
                string.IsNullOrWhiteSpace(attributeValues[index]))
                continue;
            attributes.Add(new SaveProductAttributeValueRequest(
                definitionId, attributeValues[index]!.Trim()));
        }

        var request = new SaveProductRequest(
            form["Name"].ToString().Trim(), form["Slug"].ToString().Trim(),
            form["ProductCode"].ToString().Trim(), form["Model"].ToString().Trim(),
            form["ShortDescription"].ToString().Trim(), form["Description"].ToString().Trim(),
            form["TechnicalInformation"].ToString().Trim(), brandId, vendorId, categoryId,
            form["IsActive"] == "true", form["IsPublished"] == "true",
            form["IsFeatured"] == "true", form["IsUpcoming"] == "true",
            DateTime.TryParse(form["AvailableFromUtc"], CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var available) ? available : null,
            variants, attributes, EmptyToNull(form["RowVersion"]));
        var path = "api/admin/commerce/products" + (id is int value ? $"/{value}" : "");
        var status = await api.SendAsync(
            id.HasValue ? HttpMethod.Put : HttpMethod.Post,
            path, request, await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(
            status,
            id.HasValue ? $"/admin/commerce/products/{id}?status=saved" : "/admin/commerce/catalog?status=product-saved",
            id.HasValue ? $"/admin/commerce/products/{id}?status=conflict" : "/admin/commerce/catalog?status=error");
    }

    private static async Task<IResult> SaveShippingCompanyAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !TryNullableInt(form["Id"], out var id))
            return Results.Redirect("/admin/commerce/catalog?status=invalid");
        var request = new SaveShippingCompanyRequest(
            form["Name"].ToString().Trim(), EmptyToNull(form["Email"]),
            EmptyToNull(form["Phone"]), form["IsActive"] == "true");
        var path = "api/admin/commerce/shipping-companies" + (id is int value ? $"/{value}" : "");
        var status = await api.SendAsync(
            id.HasValue ? HttpMethod.Put : HttpMethod.Post,
            path, request, await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/admin/commerce/catalog?status=shipping-saved", "/admin/commerce/catalog?status=error");
    }

    private static async Task<IResult> CreateShipmentAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !Guid.TryParse(form["OrderId"], out var orderId) ||
            !int.TryParse(form["ShippingCompanyId"], out var companyId))
            return Results.Redirect("/admin/commerce?status=invalid");
        var request = new CreateShipmentRequest(
            companyId, form["TrackingNumber"].ToString().Trim(), null);
        var status = await api.SendAsync(
            HttpMethod.Post, $"api/admin/commerce/orders/{orderId}/shipments",
            request, await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, "/admin/commerce?status=shipment-saved", "/admin/commerce?status=conflict");
    }

    private static async Task<IResult> UploadProductImageAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !int.TryParse(form["ProductId"], out var productId) ||
            form.Files.GetFile("Photo") is not { Length: > 0 and <= 5 * 1024 * 1024 } file)
            return Results.Redirect($"/admin/commerce/products/{form?["ProductId"]}?status=image-invalid");
        await using var stream = file.OpenReadStream();
        var status = await api.UploadProductImageAsync(
            productId, stream, file.FileName, file.ContentType,
            form["AltText"].ToString().Trim(), form["IsPrimary"] == "true",
            await RequireTokenAsync(context), ct);
        return RedirectByStatus(status, $"/admin/commerce/products/{productId}?status=image-saved", $"/admin/commerce/products/{productId}?status=image-error");
    }

    private static async Task<IResult> UpdateProductImageAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !int.TryParse(form["ProductId"], out var productId) ||
            !long.TryParse(form["ImageId"], out var imageId) ||
            !int.TryParse(form["SortOrder"], out var sortOrder))
            return Results.Redirect("/admin/commerce/catalog?status=invalid");
        var status = await api.SendAsync(
            HttpMethod.Put,
            $"api/admin/commerce/products/{productId}/images/{imageId}",
            new UpdateProductImageRequest(form["AltText"].ToString().Trim(), form["IsPrimary"] == "true", sortOrder),
            await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, $"/admin/commerce/products/{productId}?status=image-saved", $"/admin/commerce/products/{productId}?status=image-error");
    }

    private static async Task<IResult> DeleteProductImageAsync(
        HttpContext context, IAntiforgery antiforgery, CommerceApiClient api, CancellationToken ct)
    {
        var form = await ValidFormAsync(context, antiforgery, ct);
        if (form is null || !int.TryParse(form["ProductId"], out var productId) ||
            !long.TryParse(form["ImageId"], out var imageId))
            return Results.Redirect("/admin/commerce/catalog?status=invalid");
        var status = await api.SendAsync<object>(
            HttpMethod.Delete,
            $"api/admin/commerce/products/{productId}/images/{imageId}",
            null, await RequireTokenAsync(context), null, ct);
        return RedirectByStatus(status, $"/admin/commerce/products/{productId}?status=image-deleted", $"/admin/commerce/products/{productId}?status=image-error");
    }

    private static async Task<IFormCollection?> ValidFormAsync(
        HttpContext context,
        IAntiforgery antiforgery,
        CancellationToken ct)
    {
        if (!context.Request.HasFormContentType ||
            !await antiforgery.IsRequestValidAsync(context))
            return null;
        return await context.Request.ReadFormAsync(ct);
    }

    private static async Task<string?> TokenAsync(HttpContext context) =>
        await context.GetTokenAsync(WebScheme, "access_token");

    private static async Task<string> RequireTokenAsync(HttpContext context) =>
        await TokenAsync(context) ?? throw new InvalidOperationException("Authenticated session token is missing.");

    private static IResult RedirectByStatus(
        HttpStatusCode status,
        string success,
        string failure) => Results.Redirect(
            (int)status is >= 200 and < 300 ? success : failure);

    private static string? EmptyToNull(Microsoft.Extensions.Primitives.StringValues value)
    {
        var text = value.ToString().Trim();
        return text.Length == 0 ? null : text;
    }

    private static SaveAddressRequest AddressRequest(IFormCollection form) => new(
        form["Label"].ToString().Trim(),
        form["FullName"].ToString().Trim(),
        form["AddressLine1"].ToString().Trim(),
        EmptyToNull(form["AddressLine2"]),
        form["City"].ToString().Trim(),
        EmptyToNull(form["Region"]),
        form["PostalCode"].ToString().Trim(),
        form["CountryCode"].ToString().Trim().ToUpperInvariant(),
        form["Phone"].ToString().Trim());

    private static bool TryNullableInt(
        Microsoft.Extensions.Primitives.StringValues value,
        out int? parsed)
    {
        var text = value.ToString();
        if (string.IsNullOrWhiteSpace(text))
        {
            parsed = null;
            return true;
        }
        if (int.TryParse(text, out var number) && number > 0)
        {
            parsed = number;
            return true;
        }
        parsed = null;
        return false;
    }
}
