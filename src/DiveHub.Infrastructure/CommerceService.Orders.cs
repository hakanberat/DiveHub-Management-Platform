using System.Data;
using DiveHub.Application;
using DiveHub.Domain;
using Microsoft.EntityFrameworkCore;

namespace DiveHub.Infrastructure;

public sealed partial class CommerceService
{
    public async Task<CommerceOrderItemDto> CheckoutAsync(
        Guid userId,
        Guid guestKey,
        CheckoutRequest request,
        CancellationToken ct)
    {
        CommerceRules.Require(request.IdempotencyKey != Guid.Empty, "An idempotency key is required.");
        CommerceRules.Require(request.CartVersion >= 0, "Invalid cart version.");
        var previous = await db.CommerceOrders.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CustomerUserId == userId && x.IdempotencyKey == request.IdempotencyKey, ct);
        if (previous is not null)
        {
            CommerceRules.Require(previous.CheckoutCartVersion == request.CartVersion && previous.SourceAddressId == request.AddressId,
                "The idempotency key was already used with different checkout data.", 409);
            await QueueOrderCreatedNotificationAsync(previous, ct);
            return await GetOrderAsync(previous.Id, userId, ct);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        previous = await db.CommerceOrders
            .SingleOrDefaultAsync(x => x.CustomerUserId == userId && x.IdempotencyKey == request.IdempotencyKey, ct);
        if (previous is not null)
        {
            CommerceRules.Require(previous.CheckoutCartVersion == request.CartVersion && previous.SourceAddressId == request.AddressId,
                "The idempotency key was already used with different checkout data.", 409);
            await transaction.CommitAsync(ct);
            await QueueOrderCreatedNotificationAsync(previous, ct);
            return await GetOrderAsync(previous.Id, userId, ct);
        }

        var address = await db.CustomerAddresses.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == request.AddressId && x.CustomerUserId == userId, ct);
        CommerceRules.Require(address is not null, "Shipping address not found.", 404);
        var cart = await GetOrCreateCartAsync(guestKey, userId, ct);
        var cartItems = db.Entry(cart).Collection(x => x.Items).Query();
        await cartItems
            .Include(x => x.ProductVariant).ThenInclude(x => x.Product).ThenInclude(x => x.Brand)
            .Include(x => x.ProductVariant).ThenInclude(x => x.Product).ThenInclude(x => x.Category)
            .LoadAsync(ct);
        CommerceRules.Require(cart.Version == request.CartVersion,
            "The cart changed. Refresh it before checkout.", 409);
        CommerceRules.Require(cart.Items.Count > 0, "The cart is empty.");

        var now = DateTime.UtcNow;
        var productIds = cart.Items.Select(x => x.ProductVariant.ProductId).Distinct().ToArray();
        var variantIds = cart.Items.Select(x => x.ProductVariantId).ToArray();
        var promotions = await ActivePromotionsAsync(productIds, variantIds, now, ct);
        var currencies = cart.Items.Select(x => x.ProductVariant.Currency).Distinct().ToArray();
        CommerceRules.Require(currencies.Length == 1, "A cart can contain only one currency.", 409);

        var order = new CommerceOrder
        {
            Number = "DH-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant(),
            CustomerUserId = userId,
            IdempotencyKey = request.IdempotencyKey,
            CheckoutCartVersion = request.CartVersion,
            SourceAddressId = request.AddressId,
            Status = CommerceOrderStatus.PendingPayment,
            Currency = currencies[0],
            ShippingFullName = address!.FullName,
            ShippingAddress = FormatAddress(address),
            ShippingPhone = address.Phone
        };

        foreach (var line in cart.Items.OrderBy(x => x.ProductVariantId))
        {
            var variant = line.ProductVariant;
            var product = variant.Product;
            CommerceRules.Require(variant.IsActive && product.IsActive && product.IsPublished &&
                !product.IsUpcoming && (product.AvailableFromUtc is null || product.AvailableFromUtc <= now),
                $"{product.Name} is not available for purchase.", 409);
            CommerceRules.Require(line.Quantity is >= 1 and <= 99, "Invalid cart quantity.");
            var applicable = promotions.Where(x => x.ProductVariantId == variant.Id || x.ProductId == product.Id).ToArray();
            CommerceRules.Require(applicable.Length <= 1,
                "Overlapping promotions must be resolved before checkout.", 409);
            var unitPrice = applicable.Length == 0
                ? variant.Price
                : CommerceRules.ApplyDiscount(variant.Price, applicable[0].DiscountPercent);

            var changed = await db.ProductVariants
                .Where(x => x.Id == variant.Id && x.IsActive && x.StockQuantity == variant.StockQuantity &&
                    x.StockQuantity >= line.Quantity && x.Product.IsActive && x.Product.IsPublished)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.StockQuantity, x => x.StockQuantity - line.Quantity), ct);
            CommerceRules.Require(changed == 1,
                $"{product.Name} is unavailable or its stock changed. Refresh the cart.", 409);

            var discount = variant.Price - unitPrice;
            order.Subtotal += variant.Price * line.Quantity;
            order.DiscountTotal += discount * line.Quantity;
            order.Total += unitPrice * line.Quantity;
            order.Items.Add(new CommerceOrderItem
            {
                ProductId = product.Id,
                ProductVariantId = variant.Id,
                ProductName = product.Name,
                BrandId = product.BrandId,
                BrandName = product.Brand.Name,
                CategoryId = product.CategoryId,
                CategoryName = product.Category.Name,
                VariantName = variant.Name,
                Sku = variant.Sku,
                Quantity = line.Quantity,
                ListUnitPrice = variant.Price,
                UnitPrice = unitPrice,
                DiscountAmount = discount,
                Currency = variant.Currency
            });
            db.InventoryMovements.Add(new InventoryMovement
            {
                ProductVariantId = variant.Id,
                QuantityDelta = -line.Quantity,
                BalanceAfter = variant.StockQuantity - line.Quantity,
                Type = InventoryMovementType.Sale,
                Reason = $"Order {order.Number}",
                PerformedByUserId = userId,
                OrderId = order.Id,
                OperationKey = $"order:{order.Id}:variant:{variant.Id}:sale"
            });
        }

        CommerceRules.Require(order.Total > 0, "Invalid order total.");
        order.StatusHistory.Add(new CommerceOrderStatusHistory
        {
            Status = order.Status,
            Note = "Order created",
            ChangedByUserId = userId
        });
        db.CommerceOrders.Add(order);
        db.ShoppingCartItems.RemoveRange(cart.Items);
        cart.Currency = null;
        cart.Version++;
        cart.UpdatedAtUtc = now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        await QueueOrderCreatedNotificationAsync(order, ct);
        return await GetOrderAsync(order.Id, userId, ct);
    }

    public async Task<IReadOnlyList<CommerceOrderItemDto>> GetOrdersAsync(Guid? userId, CancellationToken ct)
    {
        var query = db.CommerceOrders.AsNoTracking().AsQueryable();
        if (userId is Guid customerId) query = query.Where(x => x.CustomerUserId == customerId);
        var orders = await query
            .OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id)
            .Take(200)
            .Include(x => x.Items)
            .Include(x => x.StatusHistory)
            .AsSplitQuery()
            .ToListAsync(ct);
        if (orders.Count == 0)
            return [];

        var ids = orders.Select(x => x.Id).ToArray();
        var payments = await db.CommercePayments.AsNoTracking()
            .Where(x => ids.Contains(x.OrderId))
            .ToDictionaryAsync(x => x.OrderId, ct);
        var shipments = await db.CommerceShipments.AsNoTracking()
            .Where(x => ids.Contains(x.OrderId))
            .ToDictionaryAsync(x => x.OrderId, ct);
        return orders.Select(order => ToOrderItem(
            order,
            payments.GetValueOrDefault(order.Id),
            shipments.GetValueOrDefault(order.Id))).ToArray();
    }

    public async Task<CommerceOrderItemDto> GetOrderAsync(Guid orderId, Guid? userId, CancellationToken ct)
    {
        var query = OrderGraph().Where(x => x.Id == orderId);
        if (userId is Guid customerId) query = query.Where(x => x.CustomerUserId == customerId);
        var order = await query.SingleOrDefaultAsync(ct);
        CommerceRules.Require(order is not null, "Order not found.", 404);
        var payment = await db.CommercePayments.AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        var shipment = await db.CommerceShipments.AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        return ToOrderItem(order!, payment, shipment);
    }

    public async Task CancelOrderAsync(Guid orderId, Guid userId, string reason, CancellationToken ct)
    {
        CommerceRules.Require(!string.IsNullOrWhiteSpace(reason) && reason.Trim().Length <= 500,
            "A cancellation reason is required (maximum 500 characters).");
        await CancelOrderCoreAsync(orderId, userId, requireOwner: true, reason.Trim(), ct);
    }

    public async Task<PaymentItem> CreatePaymentAsync(
        Guid orderId,
        Guid userId,
        CreatePaymentRequest request,
        bool localTestAllowed,
        CancellationToken ct)
    {
        CommerceRules.Require(Enum.IsDefined(request.Method), "Invalid payment method.");
        CommerceRules.Require(request.Method != CommercePaymentMethod.LocalTest || localTestAllowed,
            "Local test payments are unavailable.", 404);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await db.CommerceOrders.SingleOrDefaultAsync(
            x => x.Id == orderId && x.CustomerUserId == userId, ct);
        CommerceRules.Require(order is not null, "Order not found.", 404);
        CommerceRules.Require(order!.Status == CommerceOrderStatus.PendingPayment,
            "This order cannot accept a payment.", 409);
        var payment = await db.CommercePayments.SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        if (payment is not null)
        {
            CommerceRules.Require(payment.Method == request.Method,
                "A different payment method is already recorded for this order.", 409);
            await transaction.CommitAsync(ct);
            return ToPaymentItem(payment);
        }

        payment = new CommercePayment
        {
            OrderId = orderId,
            Method = request.Method,
            Status = CommercePaymentStatus.Pending,
            Amount = order.Total,
            Currency = order.Currency,
            CustomerReference = NullIfWhiteSpace(request.CustomerReference)
        };
        db.CommercePayments.Add(payment);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToPaymentItem(payment);
    }

    public async Task<PaymentItem> VerifyPaymentAsync(
        Guid paymentId,
        Guid adminUserId,
        VerifyPaymentRequest request,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var payment = await db.CommercePayments.Include(x => x.Order)
            .SingleOrDefaultAsync(x => x.Id == paymentId, ct);
        CommerceRules.Require(payment is not null, "Payment not found.", 404);
        CommerceRules.Require(payment!.Method is CommercePaymentMethod.BankTransfer or CommercePaymentMethod.CashOnDelivery,
            "Only manual payment methods can be verified here.", 409);
        if (payment.Status != CommercePaymentStatus.Pending)
        {
            CommerceRules.Require((payment.Status == CommercePaymentStatus.Succeeded) == request.Approved,
                "Payment already has a different terminal result.", 409);
            await transaction.CommitAsync(ct);
            await QueuePaymentNotificationAsync(payment, ct);
            return ToPaymentItem(payment);
        }
        CommerceRules.Require(payment.Order.Status == CommerceOrderStatus.PendingPayment,
            "Order is no longer payable.", 409);
        CommerceRules.Require(payment.Amount == payment.Order.Total && payment.Currency == payment.Order.Currency,
            "Payment amount or currency does not match the order.", 409);
        ApplyPaymentDecision(payment, adminUserId, request.Approved, request.ProviderReference);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await QueuePaymentNotificationAsync(payment, ct);
        return ToPaymentItem(payment);
    }

    public async Task<PaymentItem> ConfirmTestPaymentAsync(
        Guid paymentId,
        Guid userId,
        bool approved,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var payment = await db.CommercePayments.Include(x => x.Order)
            .SingleOrDefaultAsync(x => x.Id == paymentId && x.Order.CustomerUserId == userId, ct);
        CommerceRules.Require(payment is not null && payment.Method == CommercePaymentMethod.LocalTest,
            "Test payment not found.", 404);
        if (payment!.Status != CommercePaymentStatus.Pending)
        {
            await transaction.CommitAsync(ct);
            return ToPaymentItem(payment);
        }
        CommerceRules.Require(payment.Order.Status == CommerceOrderStatus.PendingPayment,
            "Order is no longer payable.", 409);
        CommerceRules.Require(payment.Amount == payment.Order.Total && payment.Currency == payment.Order.Currency,
            "Payment amount or currency does not match the order.", 409);
        ApplyPaymentDecision(payment, null, approved, "isolated-test-provider");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await QueuePaymentNotificationAsync(payment, ct);
        return ToPaymentItem(payment);
    }

    public async Task ChangeOrderStatusAsync(
        Guid orderId,
        Guid adminUserId,
        ChangeOrderStatusRequest request,
        CancellationToken ct)
    {
        CommerceRules.Require(Enum.IsDefined(request.Status), "Invalid order status.");
        if (request.Status == CommerceOrderStatus.Cancelled)
        {
            await CancelOrderCoreAsync(orderId, adminUserId, requireOwner: false,
                NullIfWhiteSpace(request.Note) ?? "Cancelled by administrator", ct);
            return;
        }
        CommerceRules.Require(request.Status is not CommerceOrderStatus.Paid and not CommerceOrderStatus.Shipped,
            "Paid status requires payment verification and shipped status requires shipment details.", 409);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await db.CommerceOrders.SingleOrDefaultAsync(x => x.Id == orderId, ct);
        CommerceRules.Require(order is not null, "Order not found.", 404);
        if (order!.Status == request.Status)
        {
            await transaction.CommitAsync(ct);
            return;
        }
        CommerceRules.Require(CommerceRules.CanTransition(order.Status, request.Status),
            $"Cannot change {order.Status} to {request.Status}.", 409);
        order.Status = request.Status;
        order.UpdatedAtUtc = DateTime.UtcNow;
        db.CommerceOrderStatusHistory.Add(new CommerceOrderStatusHistory
        {
            OrderId = order.Id,
            Status = order.Status,
            Note = NullIfWhiteSpace(request.Note),
            ChangedByUserId = adminUserId
        });
        if (order.Status == CommerceOrderStatus.Delivered)
        {
            var shipment = await db.CommerceShipments.SingleOrDefaultAsync(x => x.OrderId == order.Id, ct);
            CommerceRules.Require(shipment is not null, "Shipment not found.", 409);
            shipment!.DeliveredAtUtc ??= DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await QueueOrderStatusNotificationAsync(order, ct);
    }

    public async Task<ShipmentItem> CreateShipmentAsync(
        Guid orderId,
        Guid adminUserId,
        CreateShipmentRequest request,
        CancellationToken ct)
    {
        CommerceRules.Require(!string.IsNullOrWhiteSpace(request.TrackingNumber), "Tracking number is required.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await db.CommerceOrders.SingleOrDefaultAsync(x => x.Id == orderId, ct);
        CommerceRules.Require(order is not null, "Order not found.", 404);
        var company = await db.ShippingCompanies.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == request.ShippingCompanyId && x.IsActive, ct);
        CommerceRules.Require(company is not null, "Shipping company is unavailable.", 409);
        var existing = await db.CommerceShipments.SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        if (existing is not null)
        {
            CommerceRules.Require(existing.ShippingCompanyId == request.ShippingCompanyId &&
                existing.TrackingNumber == request.TrackingNumber.Trim(),
                "A different shipment already exists for this order.", 409);
            await transaction.CommitAsync(ct);
            return ToShipmentItem(existing);
        }
        CommerceRules.Require(order!.Status == CommerceOrderStatus.Processing,
            "Only processing orders can be shipped.", 409);
        var shipment = new CommerceShipment
        {
            OrderId = order.Id,
            ShippingCompanyId = company!.Id,
            ShippingCompanyName = company.Name,
            TrackingNumber = request.TrackingNumber.Trim(),
            ShippedAtUtc = request.ShippedAtUtc ?? DateTime.UtcNow
        };
        order.Status = CommerceOrderStatus.Shipped;
        order.UpdatedAtUtc = DateTime.UtcNow;
        db.CommerceShipments.Add(shipment);
        db.CommerceOrderStatusHistory.Add(new CommerceOrderStatusHistory
        {
            OrderId = order.Id,
            Status = order.Status,
            Note = $"Shipped with {company.Name}",
            ChangedByUserId = adminUserId
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await QueueOrderStatusNotificationAsync(order, ct);
        return ToShipmentItem(shipment);
    }

    public async Task<int> SaveShippingCompanyAsync(
        int? id,
        SaveShippingCompanyRequest request,
        CancellationToken ct)
    {
        CommerceRules.Require(!string.IsNullOrWhiteSpace(request.Name), "Shipping company name is required.");
        var company = id is null
            ? new ShippingCompany()
            : await db.ShippingCompanies.SingleOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new CommerceException("Shipping company not found.", 404);
        company.Name = request.Name.Trim();
        company.Email = NullIfWhiteSpace(request.Email);
        company.Phone = NullIfWhiteSpace(request.Phone);
        company.IsActive = request.IsActive;
        if (id is null) db.ShippingCompanies.Add(company);
        await db.SaveChangesAsync(ct);
        return company.Id;
    }

    public async Task<IReadOnlyList<ShippingCompanyItem>> GetShippingCompaniesAsync(bool admin, CancellationToken ct) =>
        await db.ShippingCompanies.AsNoTracking()
            .Where(x => admin || x.IsActive)
            .OrderBy(x => x.Name)
            .Select(x => new ShippingCompanyItem(x.Id, x.Name, x.Email, x.Phone, x.IsActive))
            .ToListAsync(ct);

    public async Task<InventoryMovementItem> AdjustInventoryAsync(
        int variantId,
        Guid adminUserId,
        AdjustInventoryRequest request,
        CancellationToken ct)
    {
        CommerceRules.Require(request.QuantityDelta != 0 && Math.Abs((long)request.QuantityDelta) <= 1_000_000,
            "Inventory adjustment must be nonzero and within the allowed range.");
        CommerceRules.Require(!string.IsNullOrWhiteSpace(request.Reason), "Inventory adjustment reason is required.");
        CommerceRules.Require(!string.IsNullOrWhiteSpace(request.OperationKey) && request.OperationKey.Length <= 120,
            "A bounded operation key is required.");
        var key = $"adjust:{request.OperationKey.Trim()}";
        var previous = await db.InventoryMovements.AsNoTracking().SingleOrDefaultAsync(x => x.OperationKey == key, ct);
        if (previous is not null) return await ToInventoryMovementAsync(previous, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var variant = await db.ProductVariants.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == variantId, ct);
        CommerceRules.Require(variant is not null, "Product variant not found.", 404);
        var newBalance = checked(variant!.StockQuantity + request.QuantityDelta);
        CommerceRules.Require(newBalance >= 0, "Inventory cannot become negative.", 409);
        var changed = await db.ProductVariants
            .Where(x => x.Id == variantId && x.StockQuantity == variant.StockQuantity)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.StockQuantity, newBalance), ct);
        CommerceRules.Require(changed == 1, "Inventory changed. Refresh and retry.", 409);
        var movement = new InventoryMovement
        {
            ProductVariantId = variantId,
            QuantityDelta = request.QuantityDelta,
            BalanceAfter = newBalance,
            Type = request.QuantityDelta > 0 ? InventoryMovementType.Receipt : InventoryMovementType.Adjustment,
            Reason = request.Reason.Trim(),
            PerformedByUserId = adminUserId,
            OperationKey = key
        };
        db.InventoryMovements.Add(movement);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await ToInventoryMovementAsync(movement, ct);
    }

    public async Task<IReadOnlyList<InventoryMovementItem>> GetInventoryMovementsAsync(
        int? variantId,
        int pageSize,
        CancellationToken ct)
    {
        CommerceRules.Require(pageSize is >= 1 and <= 500, "Page size must be between 1 and 500.");
        var query = db.InventoryMovements.AsNoTracking()
            .Include(x => x.ProductVariant).ThenInclude(x => x.Product).AsQueryable();
        if (variantId is int id) query = query.Where(x => x.ProductVariantId == id);
        return await query.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id)
            .Take(pageSize)
            .Select(x => new InventoryMovementItem(x.Id, x.ProductVariantId, x.ProductVariant.Product.Name,
                x.ProductVariant.Name, x.ProductVariant.Sku, x.QuantityDelta, x.BalanceAfter, x.Type,
                x.Reason, x.PerformedByUserId, x.OrderId, x.CreatedAtUtc))
            .ToListAsync(ct);
    }

    public async Task<CommerceDashboardItem> GetDashboardAsync(
        DateTime? fromUtc,
        DateTime? toUtc,
        CancellationToken ct)
    {
        CommerceRules.Require(fromUtc is null || toUtc is null || fromUtc <= toUtc, "Invalid report date range.");
        var orders = db.CommerceOrders.AsNoTracking().Where(x =>
            (fromUtc == null || x.CreatedAtUtc >= fromUtc) && (toUtc == null || x.CreatedAtUtc < toUtc));
        var orderCount = await orders.CountAsync(ct);
        var byStatus = await orders.GroupBy(x => x.Status)
            .Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var outOfStock = await db.ProductVariants.CountAsync(x => x.IsActive && x.StockQuantity == 0, ct);
        var lowStock = await db.ProductVariants.CountAsync(x => x.IsActive && x.StockQuantity > 0 && x.StockQuantity <= x.LowStockThreshold, ct);
        var pendingReviews = await db.ProductReviews.CountAsync(x => x.Status == ProductReviewStatus.Pending, ct);
        var openSupport = await db.CustomerSupportThreads.CountAsync(x => x.Status != CustomerSupportStatus.Resolved, ct);
        var realizedItems = db.CommerceOrderItems.AsNoTracking()
            .Where(x => db.CommercePayments.Any(p => p.OrderId == x.OrderId &&
                p.Status == CommercePaymentStatus.Succeeded &&
                (fromUtc == null || p.VerifiedAtUtc >= fromUtc) &&
                (toUtc == null || p.VerifiedAtUtc < toUtc)));
        List<CurrencyTotal> payments;
        List<TopProductItem> topProducts;
        List<DimensionSalesItem> categorySales;
        List<DimensionSalesItem> brandSales;

        if (string.Equals(
                db.Database.ProviderName,
                "Microsoft.EntityFrameworkCore.Sqlite",
                StringComparison.Ordinal))
        {
            var paymentRows = await db.CommercePayments.AsNoTracking()
                .Where(x => x.Status == CommercePaymentStatus.Succeeded &&
                    (fromUtc == null || x.VerifiedAtUtc >= fromUtc) &&
                    (toUtc == null || x.VerifiedAtUtc < toUtc))
                .Select(x => new { x.Currency, x.Amount })
                .ToListAsync(ct);
            payments = paymentRows.GroupBy(x => x.Currency)
                .Select(x => new CurrencyTotal(x.Key, x.Sum(y => y.Amount))).ToList();

            var rows = await realizedItems.Select(x => new
            {
                x.ProductId, x.ProductName, x.BrandId, x.BrandName,
                x.CategoryId, x.CategoryName, x.Currency, x.Quantity, x.UnitPrice
            }).ToListAsync(ct);
            topProducts = rows.GroupBy(x => new { x.ProductId, x.ProductName, x.Currency })
                .Select(x => new TopProductItem(x.Key.ProductId, x.Key.ProductName,
                    x.Sum(y => y.Quantity), x.Key.Currency,
                    x.Sum(y => y.UnitPrice * y.Quantity)))
                .OrderByDescending(x => x.Quantity).Take(10).ToList();
            categorySales = rows.GroupBy(x => new { x.CategoryId, x.CategoryName, x.Currency })
                .Select(x => new DimensionSalesItem(x.Key.CategoryId, x.Key.CategoryName,
                    x.Key.Currency, x.Sum(y => y.Quantity),
                    x.Sum(y => y.UnitPrice * y.Quantity)))
                .OrderByDescending(x => x.Amount).Take(50).ToList();
            brandSales = rows.GroupBy(x => new { x.BrandId, x.BrandName, x.Currency })
                .Select(x => new DimensionSalesItem(x.Key.BrandId, x.Key.BrandName,
                    x.Key.Currency, x.Sum(y => y.Quantity),
                    x.Sum(y => y.UnitPrice * y.Quantity)))
                .OrderByDescending(x => x.Amount).Take(50).ToList();
        }
        else
        {
            payments = await db.CommercePayments.AsNoTracking()
                .Where(x => x.Status == CommercePaymentStatus.Succeeded &&
                    (fromUtc == null || x.VerifiedAtUtc >= fromUtc) &&
                    (toUtc == null || x.VerifiedAtUtc < toUtc))
                .GroupBy(x => x.Currency)
                .Select(x => new CurrencyTotal(x.Key, x.Sum(y => y.Amount))).ToListAsync(ct);
            var topProductRows = await realizedItems
                .GroupBy(x => new { x.ProductId, x.ProductName, x.Currency })
                .Select(x => new
                {
                    x.Key.ProductId,
                    x.Key.ProductName,
                    Quantity = x.Sum(y => y.Quantity),
                    x.Key.Currency,
                    Amount = x.Sum(y => y.UnitPrice * y.Quantity)
                })
                .OrderByDescending(x => x.Quantity).Take(10).ToListAsync(ct);
            topProducts = topProductRows.Select(x => new TopProductItem(
                x.ProductId, x.ProductName, x.Quantity, x.Currency, x.Amount)).ToList();

            var categoryRows = await realizedItems
                .GroupBy(x => new { x.CategoryId, x.CategoryName, x.Currency })
                .Select(x => new
                {
                    x.Key.CategoryId,
                    x.Key.CategoryName,
                    x.Key.Currency,
                    Quantity = x.Sum(y => y.Quantity),
                    Amount = x.Sum(y => y.UnitPrice * y.Quantity)
                })
                .OrderByDescending(x => x.Amount).Take(50).ToListAsync(ct);
            categorySales = categoryRows.Select(x => new DimensionSalesItem(
                x.CategoryId, x.CategoryName, x.Currency, x.Quantity, x.Amount)).ToList();

            var brandRows = await realizedItems
                .GroupBy(x => new { x.BrandId, x.BrandName, x.Currency })
                .Select(x => new
                {
                    x.Key.BrandId,
                    x.Key.BrandName,
                    x.Key.Currency,
                    Quantity = x.Sum(y => y.Quantity),
                    Amount = x.Sum(y => y.UnitPrice * y.Quantity)
                })
                .OrderByDescending(x => x.Amount).Take(50).ToListAsync(ct);
            brandSales = brandRows.Select(x => new DimensionSalesItem(
                x.BrandId, x.BrandName, x.Currency, x.Quantity, x.Amount)).ToList();
        }
        return new CommerceDashboardItem(orderCount, byStatus, payments, outOfStock, lowStock,
            pendingReviews, openSupport, topProducts, categorySales, brandSales);
    }

    private async Task CancelOrderCoreAsync(
        Guid orderId,
        Guid actorUserId,
        bool requireOwner,
        string reason,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var query = db.CommerceOrders.Include(x => x.Items).Where(x => x.Id == orderId);
        if (requireOwner) query = query.Where(x => x.CustomerUserId == actorUserId);
        var order = await query.SingleOrDefaultAsync(ct);
        CommerceRules.Require(order is not null, "Order not found.", 404);
        if (order!.Status == CommerceOrderStatus.Cancelled)
        {
            await transaction.CommitAsync(ct);
            return;
        }
        CommerceRules.Require(order.Status == CommerceOrderStatus.PendingPayment,
            "Only unpaid pending orders can be cancelled.", 409);
        var payment = await db.CommercePayments.SingleOrDefaultAsync(x => x.OrderId == orderId, ct);
        CommerceRules.Require(payment?.Status != CommercePaymentStatus.Succeeded,
            "Paid orders cannot be cancelled without an approved refund workflow.", 409);
        CommerceRules.Require(order.StockReleasedAtUtc is null,
            "Order stock was already released.", 409);

        foreach (var item in order.Items.OrderBy(x => x.ProductVariantId))
        {
            var variant = await db.ProductVariants.AsNoTracking()
                .SingleAsync(x => x.Id == item.ProductVariantId, ct);
            var newBalance = checked(variant.StockQuantity + item.Quantity);
            var changed = await db.ProductVariants
                .Where(x => x.Id == variant.Id && x.StockQuantity == variant.StockQuantity)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.StockQuantity, newBalance), ct);
            CommerceRules.Require(changed == 1, "Inventory changed. Refresh and retry.", 409);
            db.InventoryMovements.Add(new InventoryMovement
            {
                ProductVariantId = variant.Id,
                QuantityDelta = item.Quantity,
                BalanceAfter = newBalance,
                Type = InventoryMovementType.CancellationReturn,
                Reason = $"Cancellation of order {order.Number}",
                PerformedByUserId = actorUserId,
                OrderId = order.Id,
                OperationKey = $"order:{order.Id}:variant:{variant.Id}:return"
            });
        }

        order.Status = CommerceOrderStatus.Cancelled;
        order.StockReleasedAtUtc = DateTime.UtcNow;
        order.UpdatedAtUtc = DateTime.UtcNow;
        if (payment is not null && payment.Status == CommercePaymentStatus.Pending)
        {
            payment.Status = CommercePaymentStatus.Failed;
            payment.VerifiedAtUtc = DateTime.UtcNow;
            payment.ProviderReference = "order-cancelled";
        }
        db.CommerceOrderStatusHistory.Add(new CommerceOrderStatusHistory
        {
            OrderId = order.Id,
            Status = order.Status,
            Note = reason,
            ChangedByUserId = actorUserId
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await QueueOrderStatusNotificationAsync(order, ct);
    }

    private void ApplyPaymentDecision(
        CommercePayment payment,
        Guid? adminUserId,
        bool approved,
        string? providerReference)
    {
        payment.Status = approved ? CommercePaymentStatus.Succeeded : CommercePaymentStatus.Failed;
        payment.VerifiedByUserId = adminUserId;
        payment.VerifiedAtUtc = DateTime.UtcNow;
        payment.ProviderReference = NullIfWhiteSpace(providerReference);
        if (approved)
        {
            payment.Order.Status = CommerceOrderStatus.Paid;
            payment.Order.UpdatedAtUtc = DateTime.UtcNow;
            db.CommerceOrderStatusHistory.Add(new CommerceOrderStatusHistory
            {
                OrderId = payment.OrderId,
                Status = CommerceOrderStatus.Paid,
                Note = "Payment verified",
                ChangedByUserId = adminUserId
            });
        }
    }

    private async Task QueuePaymentNotificationAsync(CommercePayment payment, CancellationToken ct)
    {
        await notifications.QueueCommerceAsync(payment.Order.CustomerUserId,
            CustomerNotificationKind.PaymentStatusChanged,
            $"payment:{payment.Id}:{payment.Status}",
            $"Payment {payment.Status.ToString().ToLowerInvariant()}",
            $"Payment for order {payment.Order.Number} is {payment.Status.ToString().ToLowerInvariant()}.", ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task QueueOrderCreatedNotificationAsync(
        CommerceOrder order,
        CancellationToken ct)
    {
        await notifications.QueueCommerceAsync(order.CustomerUserId,
            CustomerNotificationKind.OrderCreated,
            $"order:{order.Id}:created",
            $"Order {order.Number} received",
            "Your order has been received and is awaiting payment confirmation.", ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task QueueOrderStatusNotificationAsync(CommerceOrder order, CancellationToken ct)
    {
        await notifications.QueueCommerceAsync(order.CustomerUserId,
            CustomerNotificationKind.OrderStatusChanged,
            $"order:{order.Id}:status:{order.Status}",
            $"Order {order.Number} updated",
            $"Your order status is now {order.Status}.", ct);
        await db.SaveChangesAsync(ct);
    }

    private IQueryable<CommerceOrder> OrderGraph() => db.CommerceOrders.AsNoTracking()
        .AsSplitQuery().Include(x => x.Items).Include(x => x.StatusHistory);

    private static CommerceOrderItemDto ToOrderItem(
        CommerceOrder order,
        CommercePayment? payment,
        CommerceShipment? shipment) => new(
        order.Id, order.Number, order.CustomerUserId, order.Status, order.Subtotal,
        order.DiscountTotal, order.Total, order.Currency, order.ShippingFullName,
        order.ShippingAddress, order.ShippingPhone, order.CreatedAtUtc,
        order.Items.OrderBy(x => x.Id).Select(x => new OrderLineItem(x.Id, x.ProductId,
            x.ProductVariantId, x.ProductName, x.BrandId, x.BrandName, x.CategoryId,
            x.CategoryName, x.VariantName, x.Sku, x.Quantity,
            x.ListUnitPrice, x.UnitPrice, x.DiscountAmount, x.Currency)).ToArray(),
        order.StatusHistory.OrderBy(x => x.CreatedAtUtc)
            .Select(x => new OrderHistoryItem(x.Status, x.Note, x.CreatedAtUtc)).ToArray(),
        payment is null ? null : ToPaymentItem(payment),
        shipment is null ? null : ToShipmentItem(shipment));

    private static PaymentItem ToPaymentItem(CommercePayment payment) => new(
        payment.Id, payment.Method, payment.Status, payment.Amount, payment.Currency,
        payment.CustomerReference, payment.CreatedAtUtc);

    private static ShipmentItem ToShipmentItem(CommerceShipment shipment) => new(
        shipment.Id, shipment.ShippingCompanyId, shipment.ShippingCompanyName,
        shipment.TrackingNumber, shipment.ShippedAtUtc, shipment.DeliveredAtUtc);

    private async Task<InventoryMovementItem> ToInventoryMovementAsync(
        InventoryMovement movement,
        CancellationToken ct)
    {
        var variant = await db.ProductVariants.AsNoTracking().Include(x => x.Product)
            .SingleAsync(x => x.Id == movement.ProductVariantId, ct);
        return new InventoryMovementItem(movement.Id, variant.Id, variant.Product.Name,
            variant.Name, variant.Sku, movement.QuantityDelta, movement.BalanceAfter,
            movement.Type, movement.Reason, movement.PerformedByUserId, movement.OrderId,
            movement.CreatedAtUtc);
    }

    private static string FormatAddress(CustomerAddress address)
    {
        var parts = new[] { address.AddressLine1, address.AddressLine2, address.City,
            address.Region, address.PostalCode, address.CountryCode }
            .Where(x => !string.IsNullOrWhiteSpace(x));
        return string.Join(", ", parts);
    }
}
