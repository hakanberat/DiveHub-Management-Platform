using System.Security.Claims;
using DiveHub.Application;
using DiveHub.Domain;
using DiveHub.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DiveHub.Api;

public static class CommerceEndpoints
{
    private const long MaxPhotoBytes = 5 * 1024 * 1024;
    private const int MaxProductPhotos = 20;

    public static IEndpointRouteBuilder MapCommerceEndpoints(
        this IEndpointRouteBuilder app,
        bool enableIsolatedTestPayments)
    {
        MapPublic(app);
        MapCart(app);
        MapCustomer(app, enableIsolatedTestPayments);
        MapAdmin(app);
        return app;
    }

    private static void MapPublic(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/public/commerce");

        group.MapGet("/products", async (
            string? search,
            int? categoryId,
            int? brandId,
            int? collectionId,
            bool? featured,
            bool? upcoming,
            decimal? minimumPrice,
            decimal? maximumPrice,
            string? currency,
            string? sort,
            int? page,
            int? pageSize,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.GetProductsAsync(
                new CommerceProductQuery(
                    search,
                    categoryId,
                    brandId,
                    collectionId,
                    featured,
                    upcoming,
                    minimumPrice,
                    maximumPrice,
                    currency,
                    sort ?? "featured",
                    page ?? 1,
                    pageSize ?? 18),
                admin: false,
                ct)));

        group.MapGet("/products/{idOrSlug}", async (
            string idOrSlug,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetProductAsync(idOrSlug, admin: false, ct)));

        foreach (var kind in new[] { "brands", "vendors", "categories", "collections" })
        {
            var captured = kind;
            group.MapGet($"/{captured}", async (
                ICommerceService service,
                CancellationToken ct) => Results.Ok(
                    await service.GetLookupsAsync(captured, admin: false, ct)));
        }

        group.MapGet("/promotions", async (
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetPromotionsAsync(admin: false, ct)));

        group.MapGet("/shipping-companies", async (
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetShippingCompaniesAsync(admin: false, ct)));

        group.MapGet("/products/{productId:int}/reviews", async (
            int productId,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetReviewsAsync(productId, null, admin: false, ct)));

        group.MapGet("/products/{productId:int}/images", async (
            int productId,
            DiveHubDbContext db,
            CancellationToken ct) =>
        {
            var productExists = await db.CommerceProducts.AsNoTracking().AnyAsync(
                x => x.Id == productId && x.IsActive && x.IsPublished,
                ct);
            if (!productExists)
                return Results.NotFound();

            return Results.Ok(await ListImagesAsync(db, productId, ct));
        });

        group.MapGet("/products/{productId:int}/images/{imageId:long}/file", async (
            int productId,
            long imageId,
            DiveHubDbContext db,
            IPhotoStorage storage,
            CancellationToken ct) => await GetImageFileAsync(
                productId, imageId, publicOnly: true, db, storage, ct));
    }

    private static void MapCart(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/commerce/cart")
            .RequireRateLimiting("commerce-write");

        group.MapGet("", async (
            HttpContext context,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.GetCartAsync(
                GetCartKey(context),
                GetOptionalUserId(context.User),
                ct)));

        group.MapPost("/items", async (
            AddCartItemRequest request,
            HttpContext context,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.AddCartItemAsync(
                GetCartKey(context),
                GetOptionalUserId(context.User),
                request,
                ct)))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapPut("/items/{lineId:long}", async (
            long lineId,
            UpdateCartItemRequest request,
            HttpContext context,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.UpdateCartItemAsync(
                GetCartKey(context),
                GetOptionalUserId(context.User),
                lineId,
                request,
                ct)))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapDelete("/items/{lineId:long}", async (
            long lineId,
            long expectedCartVersion,
            HttpContext context,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.RemoveCartItemAsync(
                GetCartKey(context),
                GetOptionalUserId(context.User),
                lineId,
                expectedCartVersion,
                ct)));
    }

    private static void MapCustomer(
        IEndpointRouteBuilder app,
        bool enableIsolatedTestPayments)
    {
        var group = app.MapGroup("/api/customer/commerce")
            .RequireAuthorization("CustomerOnly")
            .RequireRateLimiting("commerce-write");

        group.MapPost("/cart/merge", async Task<IResult> (
            HttpContext context,
            ICommerceService service,
            CancellationToken ct) =>
        {
            await service.MergeCartAsync(
                GetCartKey(context), RequireUserId(context.User), ct);
            return Results.NoContent();
        });

        group.MapGet("/wishlist", async (
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetWishlistAsync(RequireUserId(user), ct)));

        group.MapPost("/wishlist/{productId:int}", async Task<IResult> (
            int productId,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) =>
        {
            await service.AddWishlistAsync(RequireUserId(user), productId, ct);
            return Results.NoContent();
        });

        group.MapDelete("/wishlist/{productId:int}", async Task<IResult> (
            int productId,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) =>
        {
            await service.RemoveWishlistAsync(RequireUserId(user), productId, ct);
            return Results.NoContent();
        });

        group.MapPost("/wishlist/{productId:int}/move-to-cart/{variantId:int}", async (
            int productId,
            int variantId,
            HttpContext context,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.MoveWishlistToCartAsync(
                RequireUserId(context.User),
                GetCartKey(context),
                productId,
                variantId,
                ct)));

        group.MapPost("/cart/items/{lineId:long}/move-to-wishlist", async (
            long lineId,
            long expectedCartVersion,
            HttpContext context,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.MoveCartItemToWishlistAsync(
                RequireUserId(context.User),
                GetCartKey(context),
                lineId,
                expectedCartVersion,
                ct)));

        group.MapGet("/addresses", async (
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetAddressesAsync(RequireUserId(user), ct)));

        group.MapPost("/addresses", async (
            SaveAddressRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Created(
                "/api/customer/commerce/addresses",
                new { id = await service.SaveAddressAsync(RequireUserId(user), null, request, ct) }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapPut("/addresses/{id:int}", async (
            int id,
            SaveAddressRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(new
            {
                id = await service.SaveAddressAsync(RequireUserId(user), id, request, ct)
            }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapDelete("/addresses/{id:int}", async Task<IResult> (
            int id,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) =>
        {
            await service.DeleteAddressAsync(RequireUserId(user), id, ct);
            return Results.NoContent();
        });

        group.MapPost("/checkout", async (
            CheckoutRequest request,
            HttpContext context,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.CheckoutAsync(
                RequireUserId(context.User),
                GetCartKey(context),
                request,
                ct)))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapGet("/orders", async (
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetOrdersAsync(RequireUserId(user), ct)));

        group.MapGet("/orders/{orderId:guid}", async (
            Guid orderId,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetOrderAsync(orderId, RequireUserId(user), ct)));

        group.MapPost("/orders/{orderId:guid}/cancel", async Task<IResult> (
            Guid orderId,
            [FromBody] CancelCommerceOrderRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) =>
        {
            await service.CancelOrderAsync(orderId, RequireUserId(user), request.Reason, ct);
            return Results.NoContent();
        }).AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapPost("/orders/{orderId:guid}/payments", async (
            Guid orderId,
            CreatePaymentRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.CreatePaymentAsync(
                orderId,
                RequireUserId(user),
                request,
                enableIsolatedTestPayments,
                ct)))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        if (enableIsolatedTestPayments)
        {
            group.MapPost("/payments/{paymentId:guid}/test-confirm", async (
                Guid paymentId,
                bool approved,
                ClaimsPrincipal user,
                ICommerceService service,
                CancellationToken ct) => Results.Ok(await service.ConfirmTestPaymentAsync(
                    paymentId, RequireUserId(user), approved, ct)));
        }

        group.MapGet("/reviews", async (
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.GetReviewsAsync(
                null, RequireUserId(user), admin: false, ct)));

        group.MapPost("/reviews", async (
            SaveReviewRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Created(
                "/api/customer/commerce/reviews",
                new { id = await service.CreateReviewAsync(RequireUserId(user), request, ct) }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapGet("/support", async (
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetSupportThreadsAsync(RequireUserId(user), ct)));

        group.MapPost("/support", async (
            CreateSupportThreadRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Created(
                "/api/customer/commerce/support",
                new { id = await service.CreateSupportThreadAsync(RequireUserId(user), request, ct) }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapPost("/support/{threadId:guid}/messages", async Task<IResult> (
            Guid threadId,
            AddSupportMessageRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) =>
        {
            await service.AddSupportMessageAsync(
                threadId, RequireUserId(user), isAdmin: false, request, ct);
            return Results.NoContent();
        }).AddEndpointFilter<DataAnnotationEndpointFilter>();
    }

    private static void MapAdmin(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/admin/commerce")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("commerce-write");

        group.MapGet("/products", async (
            string? search,
            int? categoryId,
            int? brandId,
            int? collectionId,
            string? sort,
            int? page,
            int? pageSize,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.GetProductsAsync(
                new CommerceProductQuery(
                    search,
                    categoryId,
                    brandId,
                    collectionId,
                    Sort: sort ?? "newest",
                    Page: page ?? 1,
                    PageSize: pageSize ?? 40),
                admin: true,
                ct)));

        group.MapGet("/products/{idOrSlug}", async (
            string idOrSlug,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetProductAsync(idOrSlug, admin: true, ct)));

        group.MapPost("/products", async (
            SaveProductRequest request,
            ICommerceService service,
            CancellationToken ct) => Results.Created(
                "/api/admin/commerce/products",
                new { id = await service.SaveProductAsync(null, request, ct) }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapPut("/products/{id:int}", async (
            int id,
            SaveProductRequest request,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(new
            {
                id = await service.SaveProductAsync(id, request, ct)
            }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        foreach (var kind in new[] { "brands", "vendors", "categories" })
        {
            var captured = kind;
            group.MapGet($"/{captured}", async (
                ICommerceService service,
                CancellationToken ct) => Results.Ok(
                    await service.GetLookupsAsync(captured, admin: true, ct)));

            group.MapPost($"/{captured}", async (
                SaveLookupRequest request,
                ICommerceService service,
                CancellationToken ct) => Results.Created(
                    $"/api/admin/commerce/{captured}",
                    new { id = await service.SaveLookupAsync(captured, null, request, ct) }))
                .AddEndpointFilter<DataAnnotationEndpointFilter>();

            group.MapPut($"/{captured}/{{id:int}}", async (
                int id,
                SaveLookupRequest request,
                ICommerceService service,
                CancellationToken ct) => Results.Ok(new
                {
                    id = await service.SaveLookupAsync(captured, id, request, ct)
                }))
                .AddEndpointFilter<DataAnnotationEndpointFilter>();
        }

        group.MapGet("/attributes", async (
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetLookupsAsync("attributes", admin: true, ct)));

        group.MapPost("/attributes", async (
            SaveAttributeDefinitionRequest request,
            ICommerceService service,
            CancellationToken ct) => Results.Created(
                "/api/admin/commerce/attributes",
                new { id = await service.SaveAttributeDefinitionAsync(null, request, ct) }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapPut("/attributes/{id:int}", async (
            int id,
            SaveAttributeDefinitionRequest request,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(new
            {
                id = await service.SaveAttributeDefinitionAsync(id, request, ct)
            }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapGet("/collections", async (
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetLookupsAsync("collections", admin: true, ct)));

        group.MapPost("/collections", async (
            SaveCollectionRequest request,
            ICommerceService service,
            CancellationToken ct) => Results.Created(
                "/api/admin/commerce/collections",
                new { id = await service.SaveCollectionAsync(null, request, ct) }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapPut("/collections/{id:int}", async (
            int id,
            SaveCollectionRequest request,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(new
            {
                id = await service.SaveCollectionAsync(id, request, ct)
            }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapGet("/promotions", async (
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetPromotionsAsync(admin: true, ct)));

        group.MapPost("/promotions", async (
            SavePromotionRequest request,
            ICommerceService service,
            CancellationToken ct) => Results.Created(
                "/api/admin/commerce/promotions",
                new { id = await service.SavePromotionAsync(null, request, ct) }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapPut("/promotions/{id:long}", async (
            long id,
            SavePromotionRequest request,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(new
            {
                id = await service.SavePromotionAsync(id, request, ct)
            }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapGet("/orders", async (
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.GetOrdersAsync(null, ct)));

        group.MapGet("/orders/{orderId:guid}", async (
            Guid orderId,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetOrderAsync(orderId, null, ct)));

        group.MapPost("/orders/{orderId:guid}/status", async Task<IResult> (
            Guid orderId,
            ChangeOrderStatusRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) =>
        {
            await service.ChangeOrderStatusAsync(orderId, RequireUserId(user), request, ct);
            return Results.NoContent();
        }).AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapPost("/orders/{orderId:guid}/shipments", async (
            Guid orderId,
            CreateShipmentRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.CreateShipmentAsync(
                orderId, RequireUserId(user), request, ct)))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapPost("/payments/{paymentId:guid}/verify", async (
            Guid paymentId,
            VerifyPaymentRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.VerifyPaymentAsync(
                paymentId, RequireUserId(user), request, ct)))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapGet("/shipping-companies", async (
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetShippingCompaniesAsync(admin: true, ct)));

        group.MapPost("/shipping-companies", async (
            SaveShippingCompanyRequest request,
            ICommerceService service,
            CancellationToken ct) => Results.Created(
                "/api/admin/commerce/shipping-companies",
                new { id = await service.SaveShippingCompanyAsync(null, request, ct) }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapPut("/shipping-companies/{id:int}", async (
            int id,
            SaveShippingCompanyRequest request,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(new
            {
                id = await service.SaveShippingCompanyAsync(id, request, ct)
            }))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapGet("/inventory", async (
            int? variantId,
            int? pageSize,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.GetInventoryMovementsAsync(
                variantId, pageSize ?? 100, ct)));

        group.MapPost("/inventory/{variantId:int}/adjust", async (
            int variantId,
            AdjustInventoryRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(await service.AdjustInventoryAsync(
                variantId, RequireUserId(user), request, ct)))
            .AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapGet("/reviews", async (
            int? productId,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetReviewsAsync(productId, null, admin: true, ct)));

        group.MapPost("/reviews/{reviewId:long}/moderate", async Task<IResult> (
            long reviewId,
            ModerateReviewRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) =>
        {
            await service.ModerateReviewAsync(reviewId, RequireUserId(user), request, ct);
            return Results.NoContent();
        }).AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapGet("/support", async (
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetSupportThreadsAsync(null, ct)));

        group.MapPost("/support/{threadId:guid}/messages", async Task<IResult> (
            Guid threadId,
            AddSupportMessageRequest request,
            ClaimsPrincipal user,
            ICommerceService service,
            CancellationToken ct) =>
        {
            await service.AddSupportMessageAsync(
                threadId, RequireUserId(user), isAdmin: true, request, ct);
            return Results.NoContent();
        }).AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapPost("/support/{threadId:guid}/status", async Task<IResult> (
            Guid threadId,
            ChangeSupportStatusRequest request,
            ICommerceService service,
            CancellationToken ct) =>
        {
            await service.ChangeSupportStatusAsync(threadId, request, ct);
            return Results.NoContent();
        }).AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapGet("/dashboard", async (
            DateTime? fromUtc,
            DateTime? toUtc,
            ICommerceService service,
            CancellationToken ct) => Results.Ok(
                await service.GetDashboardAsync(fromUtc, toUtc, ct)));

        group.MapGet("/products/{productId:int}/images", async (
            int productId,
            DiveHubDbContext db,
            CancellationToken ct) => Results.Ok(
                await ListImagesAsync(db, productId, ct)));

        group.MapGet("/products/{productId:int}/images/{imageId:long}/file", async (
            int productId,
            long imageId,
            DiveHubDbContext db,
            IPhotoStorage storage,
            CancellationToken ct) => await GetImageFileAsync(
                productId, imageId, publicOnly: false, db, storage, ct));

        group.MapPost("/products/{productId:int}/images", UploadImageAsync)
            .WithMetadata(
                new RequestSizeLimitAttribute(6_500_000),
                new RequestFormLimitsAttribute { MultipartBodyLengthLimit = 6_500_000 });

        group.MapPut("/products/{productId:int}/images/{imageId:long}", async Task<IResult> (
            int productId,
            long imageId,
            UpdateProductImageRequest request,
            DiveHubDbContext db,
            CancellationToken ct) =>
        {
            CommerceRules.Require(request.SortOrder is >= 0 and <= 10000, "Invalid image order.");
            CommerceRules.Require(!string.IsNullOrWhiteSpace(request.AltText), "Alternative text is required.");
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var image = await db.ProductImages.SingleOrDefaultAsync(
                x => x.Id == imageId && x.ProductId == productId, ct);
            if (image is null)
                return Results.NotFound();
            if (request.IsPrimary)
            {
                await db.ProductImages
                    .Where(x => x.ProductId == productId && x.Id != imageId && x.IsPrimary)
                    .ExecuteUpdateAsync(x => x.SetProperty(p => p.IsPrimary, false), ct);
            }
            image.AltText = request.AltText.Trim();
            image.IsPrimary = request.IsPrimary;
            image.SortOrder = request.SortOrder;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.Ok(ToImageItem(image));
        }).AddEndpointFilter<DataAnnotationEndpointFilter>();

        group.MapDelete("/products/{productId:int}/images/{imageId:long}", DeleteImageAsync);
    }

    private static async Task<IResult> UploadImageAsync(
        int productId,
        HttpContext context,
        DiveHubDbContext db,
        IPhotoStorage storage,
        CancellationToken ct)
    {
        if (!context.Request.HasFormContentType ||
            context.Request.ContentLength is > 6_500_000)
        {
            return Results.BadRequest(new { error = "Invalid upload request." });
        }

        if (!await db.CommerceProducts.AnyAsync(x => x.Id == productId, ct))
            return Results.NotFound();

        if (await db.ProductImages.CountAsync(x => x.ProductId == productId, ct) >= MaxProductPhotos)
            return Results.Conflict(new { error = "Maximum 20 product images." });

        var form = await context.Request.ReadFormAsync(ct);
        var file = form.Files.GetFile("Photo");
        var altText = form["AltText"].ToString().Trim();
        var primary = bool.TryParse(form["IsPrimary"], out var parsed) && parsed;

        if (file is null || file.Length <= 0 || file.Length > MaxPhotoBytes ||
            string.IsNullOrWhiteSpace(altText) || altText.Length > 300)
        {
            return Results.BadRequest(new { error = "Invalid image information." });
        }

        StoredPhoto stored;
        try
        {
            await using var input = file.OpenReadStream();
            stored = await storage.SaveProductAsync(
                productId, file.FileName, input, file.Length, ct);
        }
        catch (InvalidDataException)
        {
            return Results.BadRequest(new { error = "Invalid or unsupported image." });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (primary)
        {
            await db.ProductImages
                .Where(x => x.ProductId == productId && x.IsPrimary)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.IsPrimary, false), ct);
        }

        var image = new ProductImage
        {
            ProductId = productId,
            FileName = stored.FileName,
            RelativePath = stored.RelativePath,
            AltText = altText,
            ContentType = "image/webp",
            IsPrimary = primary,
            SortOrder = await db.ProductImages
                .Where(x => x.ProductId == productId)
                .Select(x => (int?)x.SortOrder)
                .MaxAsync(ct) is int max ? max + 1 : 0
        };

        db.ProductImages.Add(image);
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch
        {
            await storage.DeleteAsync(stored.RelativePath, CancellationToken.None);
            throw;
        }

        return Results.Created(
            $"/api/admin/commerce/products/{productId}/images/{image.Id}",
            ToImageItem(image));
    }

    private static async Task<IResult> DeleteImageAsync(
        int productId,
        long imageId,
        DiveHubDbContext db,
        IPhotoStorage storage,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var image = await db.ProductImages.SingleOrDefaultAsync(
            x => x.Id == imageId && x.ProductId == productId,
            ct);
        if (image is null)
            return Results.NotFound();

        db.ProductImages.Remove(image);
        await db.SaveChangesAsync(ct);

        try
        {
            await storage.DeleteAsync(image.RelativePath, ct);
        }
        catch (IOException exception)
        {
            loggerFactory.CreateLogger("ProductImages").LogError(
                exception,
                "Orphaned product image file {ImageId}.",
                imageId);
        }

        return Results.NoContent();
    }

    private static async Task<IResult> GetImageFileAsync(
        int productId,
        long imageId,
        bool publicOnly,
        DiveHubDbContext db,
        IPhotoStorage storage,
        CancellationToken ct)
    {
        var image = await db.ProductImages.AsNoTracking()
            .Where(x => x.Id == imageId && x.ProductId == productId)
            .Where(x => !publicOnly || x.Product.IsActive && x.Product.IsPublished)
            .SingleOrDefaultAsync(ct);
        if (image is null)
            return Results.NotFound();

        var stream = await storage.OpenReadAsync(image.RelativePath, ct);
        return stream is null
            ? Results.NotFound()
            : Results.File(stream, "image/webp", enableRangeProcessing: true);
    }

    private static async Task<IReadOnlyList<ProductImageItem>> ListImagesAsync(
        DiveHubDbContext db,
        int productId,
        CancellationToken ct) => await db.ProductImages.AsNoTracking()
            .Where(x => x.ProductId == productId)
            .OrderByDescending(x => x.IsPrimary)
            .ThenBy(x => x.SortOrder)
            .Select(x => new ProductImageItem(x.Id, x.AltText, x.IsPrimary, x.SortOrder))
            .ToListAsync(ct);

    private static ProductImageItem ToImageItem(ProductImage image) => new(
        image.Id,
        image.AltText,
        image.IsPrimary,
        image.SortOrder);

    private static Guid GetCartKey(HttpContext context)
    {
        var value = context.Request.Headers["X-Cart-Key"].ToString();
        CommerceRules.Require(
            Guid.TryParse(value, out var key) && key != Guid.Empty,
            "A valid X-Cart-Key header is required.");
        return key;
    }

    private static Guid RequireUserId(ClaimsPrincipal user)
    {
        var value = user.FindFirstValue(ClaimTypes.NameIdentifier);
        CommerceRules.Require(
            Guid.TryParse(value, out var userId) && userId != Guid.Empty,
            "Authentication is required.",
            StatusCodes.Status401Unauthorized);
        return userId;
    }

    private static Guid? GetOptionalUserId(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true ? RequireUserId(user) : null;

}
