using DiveHub.Application;
using DiveHub.Domain;
using DiveHub.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace DiveHub.Tests;

[Trait("Database", "SqlServer")]
public sealed class SqlServerCommerceIntegrationTests
{
    private const string PreviousMigration = "20261129000506_AddMobilePushAndCancellation";
    private const string IntegratedCommerceMigration = "20261210162206_AddIntegratedCommerce";
    private const string IdentityKeyMigration = "20261211205834_LimitIdentityKeyLengths";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [SqlServerFact]
    public async Task Competing_checkouts_for_the_last_item_are_atomic()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        CommerceSeed seed;
        await using (var setup = database.CreateContext())
            seed = await SeedAsync(setup, stock: 1);

        var firstCartKey = Guid.NewGuid();
        var secondCartKey = Guid.NewGuid();
        ShoppingCartItemDto firstCart;
        ShoppingCartItemDto secondCart;
        await using (var firstSetup = database.CreateContext())
            firstCart = await Service(firstSetup).AddCartItemAsync(
                firstCartKey, seed.CustomerId, new(seed.VariantId, 1), Ct);
        await using (var secondSetup = database.CreateContext())
            secondCart = await Service(secondSetup).AddCartItemAsync(
                secondCartKey, seed.SecondCustomerId, new(seed.VariantId, 1), Ct);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = AttemptCheckoutAsync(
            database, gate.Task, seed.CustomerId, firstCartKey,
            new(Guid.NewGuid(), firstCart.Version, seed.AddressId));
        var second = AttemptCheckoutAsync(
            database, gate.Task, seed.SecondCustomerId, secondCartKey,
            new(Guid.NewGuid(), secondCart.Version, seed.SecondAddressId));
        gate.SetResult();

        var attempts = await Task.WhenAll(first, second);
        Assert.Single(attempts, x => x.Order is not null);
        var rejected = Assert.Single(attempts, x => x.Error is not null);
        Assert.True(IsExpectedConflict(rejected.Error!), rejected.Error!.ToString());

        await using var verification = database.CreateContext();
        Assert.Equal(0, await verification.ProductVariants.AsNoTracking()
            .Where(x => x.Id == seed.VariantId)
            .Select(x => x.StockQuantity).SingleAsync(Ct));
        Assert.Equal(1, await verification.CommerceOrders.CountAsync(Ct));
        var movement = Assert.Single(await verification.InventoryMovements.AsNoTracking()
            .Where(x => x.ProductVariantId == seed.VariantId && x.Type == InventoryMovementType.Sale)
            .ToListAsync(Ct));
        Assert.Equal(-1, movement.QuantityDelta);
        Assert.Equal(0, movement.BalanceAfter);
    }

    [SqlServerFact]
    public async Task Checkout_rolls_back_prior_stock_changes_when_a_later_line_conflicts()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        CommerceSeed seed;
        await using (var setup = database.CreateContext())
            seed = await SeedAsync(setup, stock: 1, includeSecondVariant: true);

        var cartKey = Guid.NewGuid();
        ShoppingCartItemDto cart;
        await using (var cartContext = database.CreateContext())
        {
            var service = Service(cartContext);
            await service.AddCartItemAsync(cartKey, seed.CustomerId, new(seed.VariantId, 1), Ct);
            cart = await service.AddCartItemAsync(
                cartKey, seed.CustomerId, new(seed.SecondVariantId!.Value, 1), Ct);
        }

        await using (var externalChange = database.CreateContext())
        {
            await externalChange.ProductVariants
                .Where(x => x.Id == seed.SecondVariantId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.StockQuantity, 0), Ct);
        }

        await using (var checkout = database.CreateContext())
        {
            var error = await Assert.ThrowsAsync<CommerceException>(() =>
                Service(checkout).CheckoutAsync(
                    seed.CustomerId,
                    cartKey,
                    new(Guid.NewGuid(), cart.Version, seed.AddressId),
                    Ct));
            Assert.Equal(409, error.StatusCode);
        }

        await using var verification = database.CreateContext();
        var stocks = await verification.ProductVariants.AsNoTracking()
            .Where(x => x.Id == seed.VariantId || x.Id == seed.SecondVariantId)
            .OrderBy(x => x.Id)
            .Select(x => x.StockQuantity)
            .ToArrayAsync(Ct);
        Assert.Equal([1, 0], stocks);
        Assert.Empty(await verification.CommerceOrders.AsNoTracking().ToListAsync(Ct));
        Assert.Empty(await verification.InventoryMovements.AsNoTracking().ToListAsync(Ct));
        Assert.Equal(2, await verification.ShoppingCartItems.CountAsync(Ct));
    }

    [SqlServerFact]
    public async Task Checkout_is_idempotent_and_rejects_key_reuse_with_different_content()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        CommerceSeed seed;
        await using (var setup = database.CreateContext())
            seed = await SeedAsync(setup, stock: 3);

        var cartKey = Guid.NewGuid();
        ShoppingCartItemDto cart;
        await using (var cartContext = database.CreateContext())
            cart = await Service(cartContext).AddCartItemAsync(
                cartKey, seed.CustomerId, new(seed.VariantId, 1), Ct);
        var idempotencyKey = Guid.NewGuid();
        var request = new CheckoutRequest(idempotencyKey, cart.Version, seed.AddressId);

        CommerceOrderItemDto first;
        await using (var firstContext = database.CreateContext())
            first = await Service(firstContext).CheckoutAsync(seed.CustomerId, cartKey, request, Ct);
        await using (var retryContext = database.CreateContext())
        {
            var repeated = await Service(retryContext).CheckoutAsync(
                seed.CustomerId, cartKey, request, Ct);
            Assert.Equal(first.Id, repeated.Id);
        }
        await using (var conflictContext = database.CreateContext())
        {
            var conflict = await Assert.ThrowsAsync<CommerceException>(() =>
                Service(conflictContext).CheckoutAsync(
                    seed.CustomerId,
                    cartKey,
                    request with { CartVersion = request.CartVersion + 1 },
                    Ct));
            Assert.Equal(409, conflict.StatusCode);
        }

        await using var verification = database.CreateContext();
        Assert.Equal(1, await verification.CommerceOrders.CountAsync(Ct));
        Assert.Equal(1, await verification.InventoryMovements.CountAsync(
            x => x.Type == InventoryMovementType.Sale, Ct));
        Assert.Equal(2, await verification.ProductVariants
            .Where(x => x.Id == seed.VariantId)
            .Select(x => x.StockQuantity).SingleAsync(Ct));
    }

    [SqlServerFact]
    public async Task Rowversion_unique_check_and_filtered_indexes_are_enforced()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        CommerceSeed seed;
        await using (var setup = database.CreateContext())
            seed = await SeedAsync(setup, stock: 2);

        await using (var first = database.CreateContext())
        await using (var second = database.CreateContext())
        {
            var firstVariant = await first.ProductVariants.SingleAsync(x => x.Id == seed.VariantId, Ct);
            var secondVariant = await second.ProductVariants.SingleAsync(x => x.Id == seed.VariantId, Ct);
            Assert.NotEmpty(firstVariant.RowVersion);
            firstVariant.Name = "First writer";
            await first.SaveChangesAsync(Ct);
            secondVariant.Name = "Stale writer";
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(Ct));
        }

        await using (var negative = database.CreateContext())
        {
            var variant = await negative.ProductVariants.SingleAsync(x => x.Id == seed.VariantId, Ct);
            variant.StockQuantity = -1;
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => negative.SaveChangesAsync(Ct));
            Assert.Equal(547, SqlErrorNumber(error));
        }

        await using (var duplicateSku = database.CreateContext())
        {
            duplicateSku.ProductVariants.Add(new ProductVariant
            {
                ProductId = seed.ProductId,
                Name = "Duplicate",
                Sku = "SQL-REG-STD",
                Price = 10m,
                Currency = "EUR",
                StockQuantity = 1,
                IsActive = true
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => duplicateSku.SaveChangesAsync(Ct));
            Assert.Contains(SqlErrorNumber(error), new[] { 2601, 2627 });
        }

        await using (var invalidPromotion = database.CreateContext())
        {
            invalidPromotion.ProductPromotions.Add(new ProductPromotion
            {
                Name = "Invalid SQL promotion",
                ProductId = seed.ProductId,
                DiscountPercent = 0,
                StartsAtUtc = DateTime.UtcNow.AddMinutes(-1),
                EndsAtUtc = DateTime.UtcNow.AddHours(1),
                IsActive = true
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => invalidPromotion.SaveChangesAsync(Ct));
            Assert.Equal(547, SqlErrorNumber(error));
        }

        await using (var nullableIndex = database.CreateContext())
        {
            nullableIndex.ShoppingCarts.AddRange(
                new ShoppingCart { GuestKey = Guid.NewGuid() },
                new ShoppingCart { GuestKey = Guid.NewGuid() });
            await nullableIndex.SaveChangesAsync(Ct);
        }
        await using (var firstOwned = database.CreateContext())
        {
            firstOwned.ShoppingCarts.Add(new ShoppingCart
            {
                GuestKey = Guid.NewGuid(),
                CustomerUserId = seed.CustomerId
            });
            await firstOwned.SaveChangesAsync(Ct);
        }
        await using (var duplicateOwned = database.CreateContext())
        {
            duplicateOwned.ShoppingCarts.Add(new ShoppingCart
            {
                GuestKey = Guid.NewGuid(),
                CustomerUserId = seed.CustomerId
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => duplicateOwned.SaveChangesAsync(Ct));
            Assert.Contains(SqlErrorNumber(error), new[] { 2601, 2627 });
        }
    }

    [SqlServerFact]
    public async Task Concurrent_cancellation_and_payment_verification_keep_one_terminal_outcome()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        CommerceSeed seed;
        CommerceOrderItemDto order;
        PaymentItem payment;
        await using (var setup = database.CreateContext())
        {
            seed = await SeedAsync(setup, stock: 2);
            var service = Service(setup);
            order = await CreateOrderAsync(service, seed, 1);
            payment = await service.CreatePaymentAsync(
                order.Id,
                seed.CustomerId,
                new(CommercePaymentMethod.BankTransfer, "sql-race"),
                localTestAllowed: false,
                Ct);
        }

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellation = AttemptAsync(database, gate.Task, async service =>
            await service.CancelOrderAsync(order.Id, seed.CustomerId, "Concurrent cancellation", Ct));
        var verification = AttemptAsync(database, gate.Task, async service =>
            await service.VerifyPaymentAsync(
                payment.Id, seed.AdminId, new(true, "sql-race-approved"), Ct));
        gate.SetResult();

        var attempts = await Task.WhenAll(cancellation, verification);
        Assert.Single(attempts, x => x is null);
        var rejected = Assert.Single(attempts, x => x is not null);
        Assert.True(IsExpectedConflict(rejected!), rejected!.ToString());

        await using var final = database.CreateContext();
        var storedOrder = await final.CommerceOrders.AsNoTracking().SingleAsync(x => x.Id == order.Id, Ct);
        var storedPayment = await final.CommercePayments.AsNoTracking().SingleAsync(x => x.Id == payment.Id, Ct);
        var stock = await final.ProductVariants.Where(x => x.Id == seed.VariantId)
            .Select(x => x.StockQuantity).SingleAsync(Ct);
        var returns = await final.InventoryMovements.CountAsync(
            x => x.OrderId == order.Id && x.Type == InventoryMovementType.CancellationReturn, Ct);

        if (storedOrder.Status == CommerceOrderStatus.Cancelled)
        {
            Assert.Equal(CommercePaymentStatus.Failed, storedPayment.Status);
            Assert.Equal(2, stock);
            Assert.Equal(1, returns);
        }
        else
        {
            Assert.Equal(CommerceOrderStatus.Paid, storedOrder.Status);
            Assert.Equal(CommercePaymentStatus.Succeeded, storedPayment.Status);
            Assert.Equal(1, stock);
            Assert.Equal(0, returns);
        }
    }

    [SqlServerFact]
    public async Task Cancellation_returns_stock_exactly_once()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        CommerceSeed seed;
        CommerceOrderItemDto order;
        await using (var setup = database.CreateContext())
        {
            seed = await SeedAsync(setup, stock: 4);
            order = await CreateOrderAsync(Service(setup), seed, 2);
        }

        await using (var first = database.CreateContext())
            await Service(first).CancelOrderAsync(order.Id, seed.CustomerId, "First cancellation", Ct);
        await using (var repeated = database.CreateContext())
            await Service(repeated).CancelOrderAsync(order.Id, seed.CustomerId, "Repeated cancellation", Ct);

        await using var verification = database.CreateContext();
        Assert.Equal(4, await verification.ProductVariants
            .Where(x => x.Id == seed.VariantId)
            .Select(x => x.StockQuantity).SingleAsync(Ct));
        var movement = Assert.Single(await verification.InventoryMovements.AsNoTracking()
            .Where(x => x.OrderId == order.Id && x.Type == InventoryMovementType.CancellationReturn)
            .ToListAsync(Ct));
        Assert.Equal(2, movement.QuantityDelta);
        Assert.Equal(4, movement.BalanceAfter);
    }

    [SqlServerFact]
    public async Task Checkout_revalidates_campaign_price_and_snapshots_the_discount()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        CommerceSeed seed;
        await using (var setup = database.CreateContext())
            seed = await SeedAsync(setup, stock: 2);

        var cartKey = Guid.NewGuid();
        ShoppingCartItemDto cart;
        await using (var cartContext = database.CreateContext())
        {
            cart = await Service(cartContext).AddCartItemAsync(
                cartKey, seed.CustomerId, new(seed.VariantId, 1), Ct);
            Assert.Equal(100m, cart.Total);
        }
        await using (var campaignContext = database.CreateContext())
        {
            await Service(campaignContext).SavePromotionAsync(null, new(
                "SQL campaign",
                seed.ProductId,
                null,
                25m,
                DateTime.UtcNow.AddMinutes(-2),
                DateTime.UtcNow.AddHours(1),
                true), Ct);
        }

        CommerceOrderItemDto order;
        await using (var checkout = database.CreateContext())
            order = await Service(checkout).CheckoutAsync(
                seed.CustomerId,
                cartKey,
                new(Guid.NewGuid(), cart.Version, seed.AddressId),
                Ct);

        Assert.Equal(100m, order.Subtotal);
        Assert.Equal(25m, order.DiscountTotal);
        Assert.Equal(75m, order.Total);
        Assert.Equal(75m, Assert.Single(order.Items).UnitPrice);
    }

    [SqlServerFact]
    public async Task Commerce_dashboard_aggregates_paid_sales_on_sql_server()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        await using var context = database.CreateContext();
        var seed = await SeedAsync(context, stock: 2);
        var service = Service(context);
        var order = await CreateOrderAsync(service, seed, 1);
        var payment = await service.CreatePaymentAsync(
            order.Id,
            seed.CustomerId,
            new(CommercePaymentMethod.BankTransfer, "sql-dashboard"),
            localTestAllowed: false,
            Ct);
        await service.VerifyPaymentAsync(
            payment.Id,
            seed.AdminId,
            new(true, "sql-dashboard-approved"),
            Ct);

        var dashboard = await service.GetDashboardAsync(null, null, Ct);

        Assert.Equal(1, dashboard.OrderCount);
        Assert.Equal(100m, Assert.Single(dashboard.RealizedPayments).Amount);
        Assert.Equal("SQL Test Regulator", Assert.Single(dashboard.TopProducts).ProductName);
        Assert.Equal("SQL Regulators", Assert.Single(dashboard.CategorySales).Name);
        Assert.Equal("SQL Test Brand", Assert.Single(dashboard.BrandSales).Name);
    }

    [SqlServerFact]
    public async Task AddIntegratedCommerce_upgrade_preserves_identity_and_reservation_rows()
    {
        await using var database = await SqlServerTestDatabase.CreateEmptyAsync(Ct);
        await database.MigrateAsync(PreviousMigration, Ct);

        var migrationUser = User(
            "migration-user@example.test",
            "Migration Test User");
        var userId = migrationUser.Id;
        await InsertLegacyUserAsync(database.ConnectionString, migrationUser);
        long reservationId;
        await using (var previousSchema = database.CreateContext())
        {
            var activity = new Activity
            {
                Name = "Migration Test Activity",
                ShortDescription = "Synthetic migration verification",
                Description = "Synthetic reservation retained across the commerce migration.",
                Kind = ActivityKind.Dive,
                Category = "Test",
                Country = "TR",
                City = "Test City",
                Location = "Test Location",
                Price = 90m,
                Currency = "EUR",
                Duration = "1 day",
                IsPublished = true
            };
            previousSchema.Activities.Add(activity);
            await previousSchema.SaveChangesAsync(Ct);

            var reservation = new Reservation
            {
                CustomerUserId = userId,
                CustomerFullName = "Migration Test User",
                ContactEmail = "migration-user@example.test",
                ContactByEmail = true,
                ActivityDate = new DateOnly(2027, 1, 15),
                ParticipantCount = 1,
                UnitPrice = 90m,
                TotalPrice = 90m,
                Currency = "EUR",
                CustomerNotes = "Synthetic pre-commerce reservation",
                ActivityId = activity.Id
            };
            previousSchema.Reservations.Add(reservation);
            await previousSchema.SaveChangesAsync(Ct);
            reservationId = reservation.Id;
        }

        await database.MigrateAsync(null, Ct);
        await database.MigrateAsync(null, Ct);

        await using var upgraded = database.CreateContext();
        Assert.Equal(
            upgraded.Database.GetMigrations().Count(),
            (await upgraded.Database.GetAppliedMigrationsAsync(Ct)).Count());
        Assert.Equal("Migration Test User", await upgraded.Users.AsNoTracking()
            .Where(x => x.Id == userId).Select(x => x.FullName).SingleAsync(Ct));
        var reservationAfter = await upgraded.Reservations.AsNoTracking()
            .SingleAsync(x => x.Id == reservationId, Ct);
        Assert.Equal(userId, reservationAfter.CustomerUserId);
        Assert.Equal(90m, reservationAfter.TotalPrice);
        Assert.Equal(new DateOnly(2027, 1, 15), reservationAfter.ActivityDate);
        Assert.Equal(45, await ScalarIntAsync(
            database.ConnectionString,
            "SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped = 0;"));
        Assert.Equal(1, await ScalarIntAsync(
            database.ConnectionString,
            "SELECT COUNT(*) FROM sys.tables WHERE name = N'CommerceOrders';"));
    }

    [SqlServerFact]
    public async Task Identity_keys_fit_the_clustered_index_and_reject_oversized_values()
    {
        await using var database = await SqlServerTestDatabase.CreateMigratedAsync(Ct);
        var user = User("identity-index@example.test", "Identity Index Test");
        await using (var setup = database.CreateContext())
        {
            setup.Users.Add(user);
            await setup.SaveChangesAsync(Ct);
            setup.Set<IdentityUserLogin<Guid>>().Add(new()
            {
                UserId = user.Id,
                LoginProvider = new string('L', 128),
                ProviderKey = new string('K', 128),
                ProviderDisplayName = "Synthetic"
            });
            setup.Set<IdentityUserToken<Guid>>().Add(new()
            {
                UserId = user.Id,
                LoginProvider = new string('P', 128),
                Name = new string('N', 128),
                Value = "synthetic"
            });
            await setup.SaveChangesAsync(Ct);
        }

        await using (var longLogin = database.CreateContext())
        {
            longLogin.Set<IdentityUserLogin<Guid>>().Add(new()
            {
                UserId = user.Id,
                LoginProvider = new string('A', 129),
                ProviderKey = "oversized-login-key"
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => longLogin.SaveChangesAsync(Ct));
            Assert.Contains(SqlErrorNumber(error), new[] { 2628, 8152 });
        }

        await using (var longToken = database.CreateContext())
        {
            longToken.Set<IdentityUserToken<Guid>>().Add(new()
            {
                UserId = user.Id,
                LoginProvider = "oversized-token-provider",
                Name = new string('T', 129),
                Value = "synthetic"
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => longToken.SaveChangesAsync(Ct));
            Assert.Contains(SqlErrorNumber(error), new[] { 2628, 8152 });
        }
    }

    [SqlServerFact]
    public async Task Identity_key_migration_fails_closed_and_preserves_legacy_long_values()
    {
        await using var database = await SqlServerTestDatabase.CreateEmptyAsync(Ct);
        await database.MigrateAsync(IntegratedCommerceMigration, Ct);

        var user = User("legacy-identity@example.test", "Legacy Identity Test");
        await InsertLegacyUserAsync(database.ConnectionString, user);
        // Both values exceed the new 128-character contract while their
        // combined legacy clustered key remains below SQL Server's 900-byte limit.
        var longProvider = new string('P', 140);
        var longKey = new string('K', 140);
        await using (var legacy = database.CreateContext())
        {
            legacy.Set<IdentityUserLogin<Guid>>().Add(new()
            {
                UserId = user.Id,
                LoginProvider = longProvider,
                ProviderKey = longKey
            });
            legacy.Set<IdentityUserToken<Guid>>().Add(new()
            {
                UserId = user.Id,
                LoginProvider = longProvider,
                Name = longKey,
                Value = "legacy-synthetic"
            });
            await legacy.SaveChangesAsync(Ct);
        }

        var error = await Assert.ThrowsAsync<SqlException>(
            () => database.MigrateAsync(null, Ct));
        Assert.Equal(51001, error.Number);

        await using var verification = database.CreateContext();
        Assert.DoesNotContain(
            IdentityKeyMigration,
            await verification.Database.GetAppliedMigrationsAsync(Ct));
        var login = await verification.Set<IdentityUserLogin<Guid>>()
            .AsNoTracking()
            .SingleAsync(x => x.UserId == user.Id, Ct);
        var token = await verification.Set<IdentityUserToken<Guid>>()
            .AsNoTracking()
            .SingleAsync(x => x.UserId == user.Id, Ct);
        Assert.Equal(longProvider, login.LoginProvider);
        Assert.Equal(longKey, login.ProviderKey);
        Assert.Equal(longProvider, token.LoginProvider);
        Assert.Equal(longKey, token.Name);
    }

    private static CommerceService Service(DiveHubDbContext db) =>
        new(db, new RecordingNotifications());

    private static async Task<CommerceSeed> SeedAsync(
        DiveHubDbContext db,
        int stock,
        bool includeSecondVariant = false)
    {
        var customer = User("sql-customer@example.test", "SQL Customer");
        var second = User("sql-second@example.test", "SQL Second Customer");
        var admin = User("sql-admin@example.test", "SQL Admin");
        var brand = new CommerceBrand { Name = "SQL Test Brand", Slug = "sql-test-brand" };
        var vendor = new CommerceVendor { Name = "SQL Test Vendor", Slug = "sql-test-vendor" };
        var category = new ProductCategory { Name = "SQL Regulators", Slug = "sql-regulators" };
        var product = new CommerceProduct
        {
            Name = "SQL Test Regulator",
            Slug = "sql-test-regulator",
            ProductCode = "SQL-REG-001",
            Model = "SQL-R1",
            ShortDescription = "Synthetic SQL Server product",
            Description = "Synthetic product for isolated SQL Server integration tests.",
            Brand = brand,
            Vendor = vendor,
            Category = category,
            IsActive = true,
            IsPublished = true
        };
        var variant = new ProductVariant
        {
            Product = product,
            Name = "Standard",
            Sku = "SQL-REG-STD",
            Price = 100m,
            Currency = "EUR",
            StockQuantity = stock,
            LowStockThreshold = 1,
            IsActive = true
        };
        product.Variants.Add(variant);
        ProductVariant? secondVariant = null;
        if (includeSecondVariant)
        {
            secondVariant = new ProductVariant
            {
                Product = product,
                Name = "DIN",
                Sku = "SQL-REG-DIN",
                Price = 120m,
                Currency = "EUR",
                StockQuantity = stock,
                LowStockThreshold = 1,
                IsActive = true
            };
            product.Variants.Add(secondVariant);
        }
        var address = Address(customer.Id, "Primary");
        var secondAddress = Address(second.Id, "Secondary");

        db.Users.AddRange(customer, second, admin);
        db.CommerceProducts.Add(product);
        db.CustomerAddresses.AddRange(address, secondAddress);
        await db.SaveChangesAsync(Ct);
        return new CommerceSeed(
            customer.Id,
            second.Id,
            admin.Id,
            product.Id,
            variant.Id,
            secondVariant?.Id,
            address.Id,
            secondAddress.Id);
    }

    private static CustomerAddress Address(Guid userId, string label) => new()
    {
        CustomerUserId = userId,
        Label = label,
        FullName = $"{label} SQL Customer",
        AddressLine1 = "1 Synthetic Test Street",
        City = "Test City",
        PostalCode = "10000",
        CountryCode = "TR",
        Phone = "+900000000000"
    };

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

    private static async Task<CommerceOrderItemDto> CreateOrderAsync(
        CommerceService service,
        CommerceSeed seed,
        int quantity)
    {
        var cartKey = Guid.NewGuid();
        var cart = await service.AddCartItemAsync(
            cartKey, seed.CustomerId, new(seed.VariantId, quantity), Ct);
        return await service.CheckoutAsync(
            seed.CustomerId,
            cartKey,
            new(Guid.NewGuid(), cart.Version, seed.AddressId),
            Ct);
    }

    private static async Task<CheckoutAttempt> AttemptCheckoutAsync(
        SqlServerTestDatabase database,
        Task gate,
        Guid customerId,
        Guid cartKey,
        CheckoutRequest request)
    {
        await gate;
        await using var context = database.CreateContext();
        try
        {
            var order = await Service(context).CheckoutAsync(customerId, cartKey, request, Ct);
            return new CheckoutAttempt(order, null);
        }
        catch (Exception error)
        {
            return new CheckoutAttempt(null, error);
        }
    }

    private static async Task<Exception?> AttemptAsync(
        SqlServerTestDatabase database,
        Task gate,
        Func<CommerceService, Task> action)
    {
        await gate;
        await using var context = database.CreateContext();
        try
        {
            await action(Service(context));
            return null;
        }
        catch (Exception error)
        {
            return error;
        }
    }

    private static bool IsExpectedConflict(Exception error) => error is
        CommerceException { StatusCode: 409 } or
        DbUpdateConcurrencyException;

    private static int SqlErrorNumber(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql)
                return sql.Number;
        }
        return 0;
    }

    private static async Task<int> ScalarIntAsync(string connectionString, string commandText)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = commandText;
        return Convert.ToInt32(await command.ExecuteScalarAsync(Ct));
    }

    private static async Task InsertLegacyUserAsync(
        string connectionString,
        ApplicationUser user)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO [AspNetUsers]
                ([Id], [FullName], [UserName], [NormalizedUserName], [Email], [NormalizedEmail],
                 [EmailConfirmed], [PasswordHash], [SecurityStamp], [ConcurrencyStamp], [PhoneNumber],
                 [PhoneNumberConfirmed], [TwoFactorEnabled], [LockoutEnd], [LockoutEnabled], [AccessFailedCount])
            VALUES
                (@id, @fullName, @userName, @normalizedUserName, @email, @normalizedEmail,
                 0, NULL, @securityStamp, @concurrencyStamp, NULL, 0, 0, NULL, 1, 0);
            """;
        command.Parameters.AddWithValue("@id", user.Id);
        command.Parameters.AddWithValue("@fullName", user.FullName);
        command.Parameters.AddWithValue("@userName", user.UserName!);
        command.Parameters.AddWithValue("@normalizedUserName", user.NormalizedUserName!);
        command.Parameters.AddWithValue("@email", user.Email!);
        command.Parameters.AddWithValue("@normalizedEmail", user.NormalizedEmail!);
        command.Parameters.AddWithValue("@securityStamp", user.SecurityStamp!);
        command.Parameters.AddWithValue("@concurrencyStamp", user.ConcurrencyStamp!);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private sealed record CommerceSeed(
        Guid CustomerId,
        Guid SecondCustomerId,
        Guid AdminId,
        int ProductId,
        int VariantId,
        int? SecondVariantId,
        int AddressId,
        int SecondAddressId);

    private sealed record CheckoutAttempt(CommerceOrderItemDto? Order, Exception? Error);

    private sealed class RecordingNotifications : ICommerceNotificationService
    {
        public Task QueueCommerceAsync(
            Guid recipientId,
            CustomerNotificationKind kind,
            string deduplicationKey,
            string title,
            string message,
            CancellationToken ct) => Task.CompletedTask;
    }
}
