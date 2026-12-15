using System.Data;
using DiveHub.Application;
using DiveHub.Domain;
using Microsoft.EntityFrameworkCore;

namespace DiveHub.Infrastructure;

public sealed partial class CommerceService
{
    public async Task<ShoppingCartItemDto> GetCartAsync(
        Guid guestKey,
        Guid? userId,
        CancellationToken ct)
    {
        CommerceRules.Require(guestKey != Guid.Empty, "A nonempty cart key is required.");
        var cart = await GetOrCreateCartAsync(guestKey, userId, ct);
        return await BuildCartAsync(cart.Id, ct);
    }

    public async Task<ShoppingCartItemDto> AddCartItemAsync(
        Guid guestKey,
        Guid? userId,
        AddCartItemRequest request,
        CancellationToken ct)
    {
        CommerceRules.Require(request.Quantity is >= 1 and <= 99, "Quantity must be between 1 and 99.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var cart = await GetOrCreateCartAsync(guestKey, userId, ct);
        var variant = await db.ProductVariants.AsNoTracking()
            .Include(x => x.Product)
            .SingleOrDefaultAsync(x => x.Id == request.VariantId, ct);
        CommerceRules.Require(variant is not null && variant.IsActive && variant.Product.IsActive && variant.Product.IsPublished,
            "Product variant is unavailable.", 409);
        CommerceRules.Require(!variant!.Product.IsUpcoming &&
            (variant.Product.AvailableFromUtc is null || variant.Product.AvailableFromUtc <= DateTime.UtcNow),
            "Upcoming products cannot be purchased yet.", 409);
        CommerceRules.Require(cart.Currency is null || cart.Currency == variant.Currency,
            "A cart can contain only one currency.", 409);

        var line = await db.ShoppingCartItems
            .SingleOrDefaultAsync(x => x.ShoppingCartId == cart.Id && x.ProductVariantId == variant.Id, ct);
        var quantity = (line?.Quantity ?? 0) + request.Quantity;
        CommerceRules.Require(quantity is >= 1 and <= 99, "Quantity must be between 1 and 99.");
        CommerceRules.Require(quantity <= variant.StockQuantity, "Not enough stock.", 409);

        if (line is null)
        {
            db.ShoppingCartItems.Add(new ShoppingCartItem
            {
                ShoppingCartId = cart.Id,
                ProductVariantId = variant.Id,
                Quantity = quantity
            });
        }
        else
        {
            line.Quantity = quantity;
        }

        cart.Currency = variant.Currency;
        cart.Version++;
        cart.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await BuildCartAsync(cart.Id, ct);
    }

    public async Task<ShoppingCartItemDto> UpdateCartItemAsync(
        Guid guestKey,
        Guid? userId,
        long lineId,
        UpdateCartItemRequest request,
        CancellationToken ct)
    {
        CommerceRules.Require(request.Quantity is >= 1 and <= 99, "Quantity must be between 1 and 99.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var cart = await GetOrCreateCartAsync(guestKey, userId, ct);
        CommerceRules.Require(cart.Version == request.ExpectedCartVersion,
            "The cart changed. Refresh it and retry.", 409);
        var line = await db.ShoppingCartItems
            .Include(x => x.ProductVariant)
            .SingleOrDefaultAsync(x => x.Id == lineId && x.ShoppingCartId == cart.Id, ct);
        CommerceRules.Require(line is not null, "Cart item not found.", 404);
        CommerceRules.Require(line!.ProductVariant.StockQuantity >= request.Quantity,
            "Not enough stock.", 409);
        line.Quantity = request.Quantity;
        cart.Version++;
        cart.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await BuildCartAsync(cart.Id, ct);
    }

    public async Task<ShoppingCartItemDto> RemoveCartItemAsync(
        Guid guestKey,
        Guid? userId,
        long lineId,
        long expectedCartVersion,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var cart = await GetOrCreateCartAsync(guestKey, userId, ct);
        CommerceRules.Require(cart.Version == expectedCartVersion,
            "The cart changed. Refresh it and retry.", 409);
        var changed = await db.ShoppingCartItems
            .Where(x => x.Id == lineId && x.ShoppingCartId == cart.Id)
            .ExecuteDeleteAsync(ct);
        CommerceRules.Require(changed == 1, "Cart item not found.", 404);
        cart.Version++;
        cart.UpdatedAtUtc = DateTime.UtcNow;
        cart.Currency = await db.ShoppingCartItems.AnyAsync(x => x.ShoppingCartId == cart.Id, ct)
            ? cart.Currency
            : null;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await BuildCartAsync(cart.Id, ct);
    }

    public async Task MergeCartAsync(Guid guestKey, Guid userId, CancellationToken ct)
    {
        CommerceRules.Require(guestKey != Guid.Empty, "A nonempty cart key is required.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var guest = await db.ShoppingCarts
            .Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.GuestKey == guestKey, ct);
        var owned = await db.ShoppingCarts
            .Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.CustomerUserId == userId, ct);

        if (guest is null)
        {
            if (owned is null)
            {
                db.ShoppingCarts.Add(new ShoppingCart
                {
                    GuestKey = guestKey,
                    CustomerUserId = userId
                });
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
            return;
        }

        CommerceRules.Require(guest.CustomerUserId is null || guest.CustomerUserId == userId,
            "This cart belongs to another customer.", 403);
        if (owned is null || owned.Id == guest.Id)
        {
            guest.CustomerUserId = userId;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return;
        }

        CommerceRules.Require(guest.Currency is null || owned.Currency is null || guest.Currency == owned.Currency,
            "Saved and guest carts use different currencies. Empty one cart before merging.", 409);
        var variantIds = guest.Items.Concat(owned.Items).Select(x => x.ProductVariantId).Distinct().ToArray();
        var stocks = await db.ProductVariants
            .Where(x => variantIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.StockQuantity, ct);

        foreach (var source in owned.Items)
        {
            var target = guest.Items.SingleOrDefault(x => x.ProductVariantId == source.ProductVariantId);
            var quantity = source.Quantity + (target?.Quantity ?? 0);
            CommerceRules.Require(quantity <= 99 && stocks.GetValueOrDefault(source.ProductVariantId) >= quantity,
                "The merged cart exceeds available stock.", 409);
            if (target is null)
                guest.Items.Add(new ShoppingCartItem { ProductVariantId = source.ProductVariantId, Quantity = quantity });
            else
                target.Quantity = quantity;
        }

        db.ShoppingCarts.Remove(owned);
        guest.CustomerUserId = userId;
        guest.Currency ??= owned.Currency;
        guest.Version++;
        guest.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<WishlistProductItem>> GetWishlistAsync(Guid userId, CancellationToken ct)
    {
        var rows = await db.WishlistItems.AsNoTracking()
            .Where(x => x.CustomerUserId == userId)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(ct);
        if (rows.Count == 0) return [];
        var ids = rows.Select(x => x.ProductId).ToArray();
        var products = await ProductGraph(false).Where(x => ids.Contains(x.Id)).ToListAsync(ct);
        var now = DateTime.UtcNow;
        var promotions = await ActivePromotionsAsync(ids, products.SelectMany(x => x.Variants).Select(x => x.Id), now, ct);
        var mapped = products.ToDictionary(x => x.Id, x => ToProductItem(x, promotions, now));
        return rows.Where(x => mapped.ContainsKey(x.ProductId))
            .Select(x => new WishlistProductItem(x.Id, mapped[x.ProductId])).ToArray();
    }

    public async Task AddWishlistAsync(Guid userId, int productId, CancellationToken ct)
    {
        CommerceRules.Require(await db.CommerceProducts.AnyAsync(x => x.Id == productId && x.IsActive, ct),
            "Product not found.", 404);
        if (await db.WishlistItems.AnyAsync(x => x.CustomerUserId == userId && x.ProductId == productId, ct))
            return;
        db.WishlistItems.Add(new WishlistItem { CustomerUserId = userId, ProductId = productId });
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveWishlistAsync(Guid userId, int productId, CancellationToken ct)
    {
        await db.WishlistItems
            .Where(x => x.CustomerUserId == userId && x.ProductId == productId)
            .ExecuteDeleteAsync(ct);
    }

    public async Task<ShoppingCartItemDto> MoveWishlistToCartAsync(
        Guid userId,
        Guid guestKey,
        int productId,
        int variantId,
        CancellationToken ct)
    {
        CommerceRules.Require(await db.WishlistItems.AnyAsync(
            x => x.CustomerUserId == userId && x.ProductId == productId, ct), "Wishlist item not found.", 404);
        var cart = await AddCartItemAsync(guestKey, userId, new AddCartItemRequest(variantId, 1), ct);
        await RemoveWishlistAsync(userId, productId, ct);
        return cart;
    }

    public async Task<ShoppingCartItemDto> MoveCartItemToWishlistAsync(
        Guid userId,
        Guid guestKey,
        long lineId,
        long expectedCartVersion,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var cart = await GetOrCreateCartAsync(guestKey, userId, ct);
        CommerceRules.Require(cart.Version == expectedCartVersion,
            "The cart changed. Refresh it and retry.", 409);
        var line = await db.ShoppingCartItems.AsNoTracking()
            .Where(x => x.Id == lineId && x.ShoppingCartId == cart.Id)
            .Select(x => new { x.Id, x.ProductVariant.ProductId })
            .SingleOrDefaultAsync(ct);
        CommerceRules.Require(line is not null, "Cart item not found.", 404);
        if (!await db.WishlistItems.AnyAsync(
                x => x.CustomerUserId == userId && x.ProductId == line!.ProductId, ct))
        {
            db.WishlistItems.Add(new WishlistItem
            {
                CustomerUserId = userId,
                ProductId = line!.ProductId
            });
        }
        await db.ShoppingCartItems.Where(x => x.Id == line!.Id).ExecuteDeleteAsync(ct);
        cart.Version++;
        cart.UpdatedAtUtc = DateTime.UtcNow;
        cart.Currency = await db.ShoppingCartItems.AnyAsync(
            x => x.ShoppingCartId == cart.Id, ct) ? cart.Currency : null;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await BuildCartAsync(cart.Id, ct);
    }

    public async Task<IReadOnlyList<CustomerAddressItem>> GetAddressesAsync(Guid userId, CancellationToken ct) =>
        await db.CustomerAddresses.AsNoTracking()
            .Where(x => x.CustomerUserId == userId)
            .OrderBy(x => x.Label)
            .Select(x => new CustomerAddressItem(x.Id, x.Label, x.FullName, x.AddressLine1,
                x.AddressLine2, x.City, x.Region, x.PostalCode, x.CountryCode, x.Phone))
            .ToListAsync(ct);

    public async Task<int> SaveAddressAsync(
        Guid userId,
        int? id,
        SaveAddressRequest request,
        CancellationToken ct)
    {
        CommerceRules.Require(!string.IsNullOrWhiteSpace(request.FullName) &&
            !string.IsNullOrWhiteSpace(request.AddressLine1) &&
            !string.IsNullOrWhiteSpace(request.City) &&
            !string.IsNullOrWhiteSpace(request.PostalCode) &&
            !string.IsNullOrWhiteSpace(request.Phone), "Complete all required address fields.");
        var country = request.CountryCode.Trim().ToUpperInvariant();
        CommerceRules.Require(country.Length == 2 && country.All(char.IsAsciiLetter), "Use a two-letter country code.");
        var address = id is null
            ? new CustomerAddress { CustomerUserId = userId }
            : await db.CustomerAddresses.SingleOrDefaultAsync(x => x.Id == id && x.CustomerUserId == userId, ct)
                ?? throw new CommerceException("Address not found.", 404);
        address.Label = request.Label.Trim();
        address.FullName = request.FullName.Trim();
        address.AddressLine1 = request.AddressLine1.Trim();
        address.AddressLine2 = NullIfWhiteSpace(request.AddressLine2);
        address.City = request.City.Trim();
        address.Region = NullIfWhiteSpace(request.Region);
        address.PostalCode = request.PostalCode.Trim();
        address.CountryCode = country;
        address.Phone = request.Phone.Trim();
        if (id is null) db.CustomerAddresses.Add(address);
        await db.SaveChangesAsync(ct);
        return address.Id;
    }

    public async Task DeleteAddressAsync(Guid userId, int id, CancellationToken ct)
    {
        var changed = await db.CustomerAddresses
            .Where(x => x.Id == id && x.CustomerUserId == userId)
            .ExecuteDeleteAsync(ct);
        CommerceRules.Require(changed == 1, "Address not found.", 404);
    }

    private async Task<ShoppingCart> GetOrCreateCartAsync(Guid guestKey, Guid? userId, CancellationToken ct)
    {
        var cart = await db.ShoppingCarts.SingleOrDefaultAsync(x => x.GuestKey == guestKey, ct);
        if (cart is not null)
        {
            CommerceRules.Require(cart.CustomerUserId is null || cart.CustomerUserId == userId,
                "This cart belongs to another customer.", 403);
            return cart;
        }

        if (userId is Guid customerId)
        {
            cart = await db.ShoppingCarts.SingleOrDefaultAsync(x => x.CustomerUserId == customerId, ct);
            if (cart is not null) return cart;
        }

        cart = new ShoppingCart { GuestKey = guestKey, CustomerUserId = userId };
        db.ShoppingCarts.Add(cart);
        await db.SaveChangesAsync(ct);
        return cart;
    }

    private async Task<ShoppingCartItemDto> BuildCartAsync(Guid cartId, CancellationToken ct)
    {
        var cart = await db.ShoppingCarts.AsNoTracking()
            .Include(x => x.Items).ThenInclude(x => x.ProductVariant).ThenInclude(x => x.Product).ThenInclude(x => x.Images)
            .AsSplitQuery()
            .SingleAsync(x => x.Id == cartId, ct);
        var now = DateTime.UtcNow;
        var productIds = cart.Items.Select(x => x.ProductVariant.ProductId).Distinct().ToArray();
        var variantIds = cart.Items.Select(x => x.ProductVariantId).ToArray();
        var promotions = await ActivePromotionsAsync(productIds, variantIds, now, ct);
        var lines = cart.Items.OrderBy(x => x.Id).Select(line =>
        {
            var variant = line.ProductVariant;
            var product = variant.Product;
            var applicable = promotions.Where(x => x.ProductVariantId == variant.Id || x.ProductId == product.Id).ToArray();
            CommerceRules.Require(applicable.Length <= 1,
                "Overlapping promotions must be resolved before checkout.", 409);
            var price = applicable.Length == 0
                ? variant.Price
                : CommerceRules.ApplyDiscount(variant.Price, applicable[0].DiscountPercent);
            return new CartLineItem(line.Id, product.Id, variant.Id, product.Name, product.Slug,
                variant.Name, variant.Sku, variant.Price, price, line.Quantity, variant.StockQuantity,
                variant.Currency, product.Images.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.SortOrder)
                    .Select(x => (long?)x.Id).FirstOrDefault());
        }).ToArray();
        return new ShoppingCartItemDto(cart.Id, cart.Version, lines);
    }
}
