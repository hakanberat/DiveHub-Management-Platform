using DiveHub.Application;
using DiveHub.Domain;
using DiveHub.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DiveHub.Tests;

public sealed class CommerceServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Cart_enforces_ownership_stock_and_expected_version()
    {
        await using var database = new TestDatabase();
        await database.InitializeAsync();
        await using var db = database.CreateContext();
        var seed = await SeedAsync(db);
        var service = CreateService(db);
        var cartKey = Guid.NewGuid();

        var cart = await service.AddCartItemAsync(
            cartKey, seed.CustomerId, new AddCartItemRequest(seed.VariantId, 2), Ct);

        Assert.Equal(2, cart.Count);
        Assert.Equal(200m, cart.Total);

        var ownerError = await Assert.ThrowsAsync<CommerceException>(() =>
            service.GetCartAsync(cartKey, seed.SecondCustomerId, Ct));
        Assert.Equal(403, ownerError.StatusCode);

        var versionError = await Assert.ThrowsAsync<CommerceException>(() =>
            service.UpdateCartItemAsync(
                cartKey,
                seed.CustomerId,
                cart.Items[0].Id,
                new UpdateCartItemRequest(1, cart.Version - 1),
                Ct));
        Assert.Equal(409, versionError.StatusCode);

        var stockError = await Assert.ThrowsAsync<CommerceException>(() =>
            service.UpdateCartItemAsync(
                cartKey,
                seed.CustomerId,
                cart.Items[0].Id,
                new UpdateCartItemRequest(6, cart.Version),
                Ct));
        Assert.Equal(409, stockError.StatusCode);
    }

    [Fact]
    public async Task Checkout_is_idempotent_and_cancellation_restores_stock_once()
    {
        await using var database = new TestDatabase();
        await database.InitializeAsync();
        await using var db = database.CreateContext();
        var seed = await SeedAsync(db);
        var service = CreateService(db);
        var cartKey = Guid.NewGuid();
        var cart = await service.AddCartItemAsync(
            cartKey, seed.CustomerId, new AddCartItemRequest(seed.VariantId, 2), Ct);
        var key = Guid.NewGuid();
        var request = new CheckoutRequest(key, cart.Version, seed.AddressId);

        var first = await service.CheckoutAsync(seed.CustomerId, cartKey, request, Ct);
        var repeated = await service.CheckoutAsync(seed.CustomerId, cartKey, request, Ct);

        Assert.Equal(first.Id, repeated.Id);
        Assert.Equal(1, await db.CommerceOrders.CountAsync(Ct));
        Assert.Equal(3, await db.ProductVariants
            .Where(x => x.Id == seed.VariantId)
            .Select(x => x.StockQuantity)
            .SingleAsync(Ct));

        await service.CancelOrderAsync(first.Id, seed.CustomerId, "Changed plans", Ct);
        await service.CancelOrderAsync(first.Id, seed.CustomerId, "Again", Ct);
        Assert.Equal(5, await db.ProductVariants
            .Where(x => x.Id == seed.VariantId)
            .Select(x => x.StockQuantity)
            .SingleAsync(Ct));
        Assert.Equal(1, await db.InventoryMovements.CountAsync(x =>
            x.OrderId == first.Id && x.Type == InventoryMovementType.CancellationReturn, Ct));
    }

    [Fact]
    public async Task Active_promotion_is_snapshotted_at_checkout()
    {
        await using var database = new TestDatabase();
        await database.InitializeAsync();
        await using var db = database.CreateContext();
        var seed = await SeedAsync(db);
        var service = CreateService(db);
        await service.SavePromotionAsync(null, new SavePromotionRequest(
            "Launch offer",
            seed.ProductId,
            null,
            20m,
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddDays(1),
            true), Ct);

        var cartKey = Guid.NewGuid();
        var cart = await service.AddCartItemAsync(
            cartKey, seed.CustomerId, new AddCartItemRequest(seed.VariantId, 1), Ct);
        var order = await service.CheckoutAsync(
            seed.CustomerId,
            cartKey,
            new CheckoutRequest(Guid.NewGuid(), cart.Version, seed.AddressId),
            Ct);

        Assert.Equal(100m, order.Subtotal);
        Assert.Equal(20m, order.DiscountTotal);
        Assert.Equal(80m, order.Total);
        Assert.Equal(80m, order.Items[0].UnitPrice);
    }

    [Fact]
    public async Task Payment_verification_changes_order_only_after_admin_decision()
    {
        await using var database = new TestDatabase();
        await database.InitializeAsync();
        await using var db = database.CreateContext();
        var seed = await SeedAsync(db);
        var service = CreateService(db);
        var order = await CreateOrderAsync(service, seed);

        var payment = await service.CreatePaymentAsync(
            order.Id,
            seed.CustomerId,
            new CreatePaymentRequest(CommercePaymentMethod.BankTransfer, "customer-ref"),
            localTestAllowed: false,
            Ct);

        Assert.Equal(CommercePaymentStatus.Pending, payment.Status);
        Assert.Equal(CommerceOrderStatus.PendingPayment,
            (await service.GetOrderAsync(order.Id, seed.CustomerId, Ct)).Status);

        var verified = await service.VerifyPaymentAsync(
            payment.Id,
            seed.AdminId,
            new VerifyPaymentRequest(true, "bank-ref"),
            Ct);

        Assert.Equal(CommercePaymentStatus.Succeeded, verified.Status);
        Assert.Equal(CommerceOrderStatus.Paid,
            (await service.GetOrderAsync(order.Id, seed.CustomerId, Ct)).Status);
        var dashboard = await service.GetDashboardAsync(null, null, Ct);
        Assert.Equal(100m, Assert.Single(dashboard.RealizedPayments).Amount);
        Assert.Equal("Regulators", Assert.Single(dashboard.CategorySales).Name);
        Assert.Equal("Test Brand", Assert.Single(dashboard.BrandSales).Name);

        var repeated = await service.VerifyPaymentAsync(
            payment.Id,
            seed.AdminId,
            new VerifyPaymentRequest(true, "again"),
            Ct);
        Assert.Equal(CommercePaymentStatus.Succeeded, repeated.Status);

        var conflictingDecision = await Assert.ThrowsAsync<CommerceException>(() =>
            service.VerifyPaymentAsync(
                payment.Id,
                seed.AdminId,
                new VerifyPaymentRequest(false, "conflicting"),
                Ct));
        Assert.Equal(409, conflictingDecision.StatusCode);
    }

    [Fact]
    public async Task Reviews_and_support_apply_moderation_and_ownership_rules()
    {
        await using var database = new TestDatabase();
        await database.InitializeAsync();
        await using var db = database.CreateContext();
        var seed = await SeedAsync(db);
        var notifications = new RecordingNotifications();
        var service = new CommerceService(db, notifications);

        var reviewId = await service.CreateReviewAsync(
            seed.CustomerId,
            new SaveReviewRequest(seed.ProductId, "Reliable regulator", "Comfortable and reliable on multiple dives."),
            Ct);
        Assert.Empty(await service.GetReviewsAsync(seed.ProductId, null, admin: false, Ct));
        Assert.Single(await service.GetReviewsAsync(seed.ProductId, seed.CustomerId, admin: false, Ct));
        Assert.Empty(await service.GetReviewsAsync(seed.ProductId, seed.SecondCustomerId, admin: false, Ct));

        await service.ModerateReviewAsync(
            reviewId,
            seed.AdminId,
            new ModerateReviewRequest(ProductReviewStatus.Approved),
            Ct);
        Assert.Single(await service.GetReviewsAsync(seed.ProductId, null, admin: false, Ct));
        Assert.Single(await service.GetReviewsAsync(seed.ProductId, seed.CustomerId, admin: false, Ct));
        Assert.Empty(await service.GetReviewsAsync(seed.ProductId, seed.SecondCustomerId, admin: false, Ct));

        var duplicate = await Assert.ThrowsAsync<CommerceException>(() =>
            service.CreateReviewAsync(
                seed.CustomerId,
                new SaveReviewRequest(seed.ProductId, "Second", "A second review is not allowed."),
                Ct));
        Assert.Equal(409, duplicate.StatusCode);

        var threadId = await service.CreateSupportThreadAsync(
            seed.CustomerId,
            new CreateSupportThreadRequest("Delivery question", "When will this order ship?"),
            Ct);
        var ownershipError = await Assert.ThrowsAsync<CommerceException>(() =>
            service.AddSupportMessageAsync(
                threadId,
                seed.SecondCustomerId,
                false,
                new AddSupportMessageRequest("I should not see this thread."),
                Ct));
        Assert.Equal(404, ownershipError.StatusCode);

        await service.AddSupportMessageAsync(
            threadId,
            seed.AdminId,
            true,
            new AddSupportMessageRequest("Your order is being prepared."),
            Ct);
        Assert.Single(notifications.Items);
        Assert.Equal(CustomerNotificationKind.SupportReply, notifications.Items[0].Kind);
    }

    [Fact]
    public async Task Catalog_rejects_category_cycles_duplicate_skus_and_invalid_promotions()
    {
        await using var database = new TestDatabase();
        await database.InitializeAsync();
        await using var db = database.CreateContext();
        var seed = await SeedAsync(db);
        var service = CreateService(db);

        var rootId = await service.SaveLookupAsync(
            "categories",
            null,
            new SaveLookupRequest("Exposure suits", "exposure-suits"),
            Ct);
        Assert.True(rootId > 0);

        var childId = await service.SaveLookupAsync(
            "categories",
            null,
            new SaveLookupRequest("Masks", "masks", ParentId: seed.CategoryId),
            Ct);
        var cycle = await Assert.ThrowsAsync<CommerceException>(() =>
            service.SaveLookupAsync(
                "categories",
                seed.CategoryId,
                new SaveLookupRequest("Regulators", "regulators", ParentId: childId),
                Ct));
        Assert.Equal(409, cycle.StatusCode);

        var duplicateSku = await Assert.ThrowsAsync<CommerceException>(() =>
            service.SaveProductAsync(null, new SaveProductRequest(
                "Duplicate SKU product", "duplicate-sku-product", "DUP-1", "", "Description",
                "Long product description", "", seed.BrandId, seed.VendorId, seed.CategoryId,
                true, true, false, false, null,
                [
                    new(null, "One", "DUP-SKU", 10m, "EUR", 1, true),
                    new(null, "Two", "DUP-SKU", 12m, "EUR", 1, true)
                ], [], null), Ct));
        Assert.Equal(400, duplicateSku.StatusCode);

        var invalidPromotion = await Assert.ThrowsAsync<CommerceException>(() =>
            service.SavePromotionAsync(null, new SavePromotionRequest(
                "Invalid", seed.ProductId, null, 0m,
                DateTime.UtcNow, DateTime.UtcNow.AddHours(-1), true), Ct));
        Assert.Equal(400, invalidPromotion.StatusCode);
    }

    [Fact]
    public async Task Upcoming_products_and_mixed_currency_carts_are_rejected()
    {
        await using var database = new TestDatabase();
        await database.InitializeAsync();
        await using var db = database.CreateContext();
        var seed = await SeedAsync(db);
        var service = CreateService(db);
        var key = Guid.NewGuid();
        var product = await db.CommerceProducts.SingleAsync(x => x.Id == seed.ProductId, Ct);
        product.IsUpcoming = true;
        product.AvailableFromUtc = DateTime.UtcNow.AddDays(2);
        await db.SaveChangesAsync(Ct);

        var upcoming = await Assert.ThrowsAsync<CommerceException>(() =>
            service.AddCartItemAsync(key, seed.CustomerId, new(seed.VariantId, 1), Ct));
        Assert.Equal(409, upcoming.StatusCode);

        product.IsUpcoming = false;
        product.AvailableFromUtc = null;
        var usdProduct = new CommerceProduct
        {
            Name = "USD Mask", Slug = "usd-mask", ProductCode = "MASK-USD", Model = "M1",
            ShortDescription = "Currency test", Description = "Synthetic currency mismatch product.",
            BrandId = seed.BrandId, VendorId = seed.VendorId, CategoryId = seed.CategoryId,
            IsActive = true, IsPublished = true, RowVersion = []
        };
        var usdVariant = new ProductVariant
        {
            Product = usdProduct, Name = "Standard", Sku = "MASK-USD-1", Price = 50m,
            Currency = "USD", StockQuantity = 2, IsActive = true, RowVersion = []
        };
        usdProduct.Variants.Add(usdVariant);
        db.CommerceProducts.Add(usdProduct);
        await db.SaveChangesAsync(Ct);

        await service.AddCartItemAsync(key, seed.CustomerId, new(seed.VariantId, 1), Ct);
        var mismatch = await Assert.ThrowsAsync<CommerceException>(() =>
            service.AddCartItemAsync(key, seed.CustomerId, new(usdVariant.Id, 1), Ct));
        Assert.Equal(409, mismatch.StatusCode);
    }

    [Fact]
    public async Task Checkout_key_reuse_with_different_data_conflicts_and_stock_cannot_go_negative()
    {
        await using var database = new TestDatabase();
        await database.InitializeAsync();
        await using var db = database.CreateContext();
        var seed = await SeedAsync(db);
        var service = CreateService(db);
        var firstCartKey = Guid.NewGuid();
        var firstCart = await service.AddCartItemAsync(
            firstCartKey, seed.CustomerId, new(seed.VariantId, 5), Ct);
        var checkoutKey = Guid.NewGuid();
        await service.CheckoutAsync(
            seed.CustomerId, firstCartKey,
            new(checkoutKey, firstCart.Version, seed.AddressId), Ct);

        var keyConflict = await Assert.ThrowsAsync<CommerceException>(() =>
            service.CheckoutAsync(
                seed.CustomerId, firstCartKey,
                new(checkoutKey, firstCart.Version + 1, seed.AddressId), Ct));
        Assert.Equal(409, keyConflict.StatusCode);

        var secondCartKey = Guid.NewGuid();
        var unavailable = await Assert.ThrowsAsync<CommerceException>(() =>
            service.AddCartItemAsync(secondCartKey, seed.SecondCustomerId, new(seed.VariantId, 1), Ct));
        Assert.Equal(409, unavailable.StatusCode);
        Assert.Equal(0, await db.ProductVariants.Where(x => x.Id == seed.VariantId)
            .Select(x => x.StockQuantity).SingleAsync(Ct));
    }

    [Fact]
    public async Task Shipment_keeps_company_snapshot_after_company_is_renamed()
    {
        await using var database = new TestDatabase();
        await database.InitializeAsync();
        await using var db = database.CreateContext();
        var seed = await SeedAsync(db);
        var service = CreateService(db);
        var order = await CreateOrderAsync(service, seed);
        var payment = await service.CreatePaymentAsync(
            order.Id, seed.CustomerId,
            new(CommercePaymentMethod.BankTransfer, null), false, Ct);
        await service.VerifyPaymentAsync(
            payment.Id, seed.AdminId, new(true, "verified"), Ct);
        await service.ChangeOrderStatusAsync(
            order.Id, seed.AdminId,
            new(CommerceOrderStatus.Processing, null), Ct);
        var companyId = await service.SaveShippingCompanyAsync(
            null, new("Original Cargo", null, null, true), Ct);
        await service.CreateShipmentAsync(
            order.Id, seed.AdminId,
            new(companyId, "TRACK-1", null), Ct);
        await service.SaveShippingCompanyAsync(
            companyId, new("Renamed Cargo", null, null, true), Ct);

        var stored = await service.GetOrderAsync(order.Id, seed.CustomerId, Ct);
        Assert.Equal("Original Cargo", stored.Shipment!.ShippingCompanyName);
        Assert.Equal(CommerceOrderStatus.Shipped, stored.Status);
    }

    [Fact]
    public async Task Login_cart_merge_combines_quantities_and_wishlist_move_removes_favorite()
    {
        await using var database = new TestDatabase();
        await database.InitializeAsync();
        await using var db = database.CreateContext();
        var seed = await SeedAsync(db);
        var service = CreateService(db);
        var guestKey = Guid.NewGuid();
        var ownedKey = Guid.NewGuid();
        await service.AddCartItemAsync(guestKey, null, new(seed.VariantId, 1), Ct);
        await service.AddCartItemAsync(ownedKey, seed.CustomerId, new(seed.VariantId, 1), Ct);

        await service.MergeCartAsync(guestKey, seed.CustomerId, Ct);
        var merged = await service.GetCartAsync(guestKey, seed.CustomerId, Ct);
        Assert.Equal(2, merged.Count);
        Assert.Equal(1, await db.ShoppingCarts.CountAsync(
            x => x.CustomerUserId == seed.CustomerId, Ct));

        await service.AddWishlistAsync(seed.CustomerId, seed.ProductId, Ct);
        var moved = await service.MoveWishlistToCartAsync(
            seed.CustomerId, guestKey, seed.ProductId, seed.VariantId, Ct);
        Assert.Equal(3, moved.Count);
        Assert.Empty(await service.GetWishlistAsync(seed.CustomerId, Ct));
    }

    private static CommerceService CreateService(DiveHubDbContext db) =>
        new(db, new RecordingNotifications());

    private static async Task<CommerceOrderItemDto> CreateOrderAsync(
        CommerceService service,
        CommerceSeed seed)
    {
        var cartKey = Guid.NewGuid();
        var cart = await service.AddCartItemAsync(
            cartKey, seed.CustomerId, new AddCartItemRequest(seed.VariantId, 1), Ct);
        return await service.CheckoutAsync(
            seed.CustomerId,
            cartKey,
            new CheckoutRequest(Guid.NewGuid(), cart.Version, seed.AddressId),
            Ct);
    }

    private static async Task<CommerceSeed> SeedAsync(DiveHubDbContext db)
    {
        var customer = User("customer@example.test", "Customer");
        var second = User("second@example.test", "Second Customer");
        var admin = User("admin@example.test", "Admin");
        var brand = new CommerceBrand { Name = "Test Brand", Slug = "test-brand" };
        var vendor = new CommerceVendor { Name = "Test Vendor", Slug = "test-vendor" };
        var category = new ProductCategory { Name = "Regulators", Slug = "regulators" };
        var product = new CommerceProduct
        {
            Name = "Test Regulator",
            Slug = "test-regulator",
            ProductCode = "REG-001",
            Model = "R1",
            ShortDescription = "Synthetic test product",
            Description = "Synthetic test product for isolated service verification.",
            Brand = brand,
            Vendor = vendor,
            Category = category,
            IsActive = true,
            IsPublished = true,
            RowVersion = []
        };
        var variant = new ProductVariant
        {
            Product = product,
            Name = "Standard",
            Sku = "REG-001-STD",
            Price = 100m,
            Currency = "EUR",
            StockQuantity = 5,
            LowStockThreshold = 2,
            IsActive = true,
            RowVersion = []
        };
        product.Variants.Add(variant);
        var address = new CustomerAddress
        {
            CustomerUserId = customer.Id,
            Label = "Home",
            FullName = "Test Customer",
            AddressLine1 = "1 Test Street",
            City = "Test City",
            PostalCode = "10000",
            CountryCode = "TR",
            Phone = "+900000000000"
        };

        db.Users.AddRange(customer, second, admin);
        db.CommerceProducts.Add(product);
        db.CustomerAddresses.Add(address);
        await db.SaveChangesAsync(Ct);
        return new CommerceSeed(
            customer.Id, second.Id, admin.Id,
            brand.Id, vendor.Id, category.Id,
            product.Id, variant.Id, address.Id);
    }

    private static ApplicationUser User(string email, string fullName) => new()
    {
        Id = Guid.NewGuid(),
        UserName = email,
        NormalizedUserName = email.ToUpperInvariant(),
        Email = email,
        NormalizedEmail = email.ToUpperInvariant(),
        FullName = fullName,
        SecurityStamp = Guid.NewGuid().ToString("N"),
        ConcurrencyStamp = Guid.NewGuid().ToString("N")
    };

    private sealed record CommerceSeed(
        Guid CustomerId,
        Guid SecondCustomerId,
        Guid AdminId,
        int BrandId,
        int VendorId,
        int CategoryId,
        int ProductId,
        int VariantId,
        int AddressId);

    private sealed class RecordingNotifications : ICommerceNotificationService
    {
        public List<(Guid RecipientId, CustomerNotificationKind Kind, string Key)> Items { get; } = [];

        public Task QueueCommerceAsync(
            Guid recipientId,
            CustomerNotificationKind kind,
            string deduplicationKey,
            string title,
            string message,
            CancellationToken ct)
        {
            Items.Add((recipientId, kind, deduplicationKey));
            return Task.CompletedTask;
        }
    }
}
