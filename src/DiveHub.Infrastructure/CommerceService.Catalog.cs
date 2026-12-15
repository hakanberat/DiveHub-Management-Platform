using System.Text.RegularExpressions;
using DiveHub.Application;
using DiveHub.Domain;
using Microsoft.EntityFrameworkCore;

namespace DiveHub.Infrastructure;

public sealed partial class CommerceService(
    DiveHubDbContext db,
    ICommerceNotificationService notifications) : ICommerceService
{
    private static readonly Regex SlugPattern = new(
        "^[a-z0-9]+(?:-[a-z0-9]+)*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public async Task<CommercePage<CommerceProductItem>> GetProductsAsync(
        CommerceProductQuery query,
        bool admin,
        CancellationToken ct)
    {
        CommerceRules.Require(query.Page is >= 1 and <= 10000, "Invalid page.");
        CommerceRules.Require(query.PageSize is >= 1 and <= 60, "Page size must be between 1 and 60.");
        CommerceRules.Require(query.Search?.Length is not > 150, "Search is too long.");
        CommerceRules.Require(query.MinimumPrice is null or >= 0 && query.MaximumPrice is null or >= 0,
            "Price filters cannot be negative.");
        CommerceRules.Require(query.MinimumPrice is null || query.MaximumPrice is null ||
            query.MinimumPrice <= query.MaximumPrice, "Minimum price exceeds maximum price.");

        var currency = string.IsNullOrWhiteSpace(query.Currency)
            ? null
            : CommerceRules.NormalizeCurrency(query.Currency);

        var products = db.CommerceProducts.AsNoTracking().AsQueryable();
        var now = DateTime.UtcNow;

        if (!admin)
            products = products.Where(x => x.IsActive && x.IsPublished);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            products = products.Where(x =>
                x.Name.Contains(term) ||
                x.ProductCode.Contains(term) ||
                x.Model.Contains(term) ||
                x.ShortDescription.Contains(term) ||
                x.AttributeValues.Any(v => v.Value.Contains(term)));
        }

        if (query.CategoryId is int categoryId)
        {
            var categoryIds = await GetCategoryAndDescendantsAsync(categoryId, ct);
            products = products.Where(x => categoryIds.Contains(x.CategoryId));
        }

        if (query.BrandId is int brandId)
            products = products.Where(x => x.BrandId == brandId);

        if (query.CollectionId is int collectionId)
            products = products.Where(x => db.ProductCollectionItems.Any(i =>
                i.CollectionId == collectionId && i.ProductId == x.Id));

        if (query.Featured is bool featured)
            products = products.Where(x => x.IsFeatured == featured);

        if (query.Upcoming is bool upcoming)
            products = products.Where(x => x.IsUpcoming == upcoming);

        if (currency is not null)
            products = products.Where(x => x.Variants.Any(v => v.Currency == currency));

        if (query.MinimumPrice is decimal minimum)
            products = products.Where(x => x.Variants.Any(v => v.Price >= minimum));

        if (query.MaximumPrice is decimal maximum)
            products = products.Where(x => x.Variants.Any(v => v.Price <= maximum));

        products = query.Sort switch
        {
            "featured" => products.OrderByDescending(x => x.IsFeatured).ThenByDescending(x => x.CreatedAtUtc),
            "newest" => products.OrderByDescending(x => x.CreatedAtUtc),
            "name" => products.OrderBy(x => x.Name),
            "price-asc" => products.OrderBy(x => x.Variants.Where(v => v.IsActive).Min(v => v.Price)),
            "price-desc" => products.OrderByDescending(x => x.Variants.Where(v => v.IsActive).Max(v => v.Price)),
            _ => throw new CommerceException("Unsupported sort option.")
        };

        var total = await products.CountAsync(ct);
        var ids = await products
            .Select(x => x.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(ct);

        var loaded = await ProductGraph(admin)
            .Where(x => ids.Contains(x.Id))
            .ToListAsync(ct);

        var promotions = await ActivePromotionsAsync(
            loaded.Select(x => x.Id),
            loaded.SelectMany(x => x.Variants).Select(x => x.Id),
            now,
            ct);

        var byId = loaded.ToDictionary(x => x.Id);
        var items = ids.Select(id => ToProductItem(byId[id], promotions, now)).ToArray();
        return new CommercePage<CommerceProductItem>(items, total, query.Page, query.PageSize);
    }

    public async Task<CommerceProductItem> GetProductAsync(
        string idOrSlug,
        bool admin,
        CancellationToken ct)
    {
        var query = ProductGraph(admin);
        CommerceProduct? product;

        if (int.TryParse(idOrSlug, out var id))
            product = await query.SingleOrDefaultAsync(x => x.Id == id, ct);
        else
            product = await query.SingleOrDefaultAsync(x => x.Slug == idOrSlug, ct);

        CommerceRules.Require(product is not null, "Product not found.", 404);
        var now = DateTime.UtcNow;
        var promotions = await ActivePromotionsAsync(
            [product!.Id],
            product.Variants.Select(x => x.Id),
            now,
            ct);
        return ToProductItem(product, promotions, now);
    }

    public async Task<IReadOnlyList<CommerceLookupItem>> GetLookupsAsync(
        string kind,
        bool admin,
        CancellationToken ct)
    {
        return kind switch
        {
            "brands" => await db.CommerceBrands.AsNoTracking()
                .Where(x => admin || x.IsActive)
                .OrderBy(x => x.Name)
                .Select(x => new CommerceLookupItem(x.Id, x.Name, x.Slug, x.IsActive))
                .ToListAsync(ct),
            "vendors" => await db.CommerceVendors.AsNoTracking()
                .Where(x => admin || x.IsActive)
                .OrderBy(x => x.Name)
                .Select(x => new CommerceLookupItem(x.Id, x.Name, x.Slug, x.IsActive))
                .ToListAsync(ct),
            "categories" => await db.ProductCategories.AsNoTracking()
                .Where(x => admin || x.IsActive)
                .OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
                .Select(x => new CommerceLookupItem(x.Id, x.Name, x.Slug, x.IsActive, x.ParentId, x.SortOrder))
                .ToListAsync(ct),
            "collections" => await db.ProductCollections.AsNoTracking()
                .Where(x => admin || x.IsActive)
                .OrderBy(x => x.SortOrder).ThenBy(x => x.Name)
                .Select(x => new CommerceLookupItem(x.Id, x.Name, x.Slug, x.IsActive, null, x.SortOrder))
                .ToListAsync(ct),
            "attributes" => await db.ProductAttributeDefinitions.AsNoTracking()
                .OrderBy(x => x.Name)
                .Select(x => new CommerceLookupItem(x.Id, x.Name, x.Unit ?? "", true, x.CategoryId))
                .ToListAsync(ct),
            _ => throw new CommerceException("Unknown catalog resource.", 404)
        };
    }

    public async Task<int> SaveLookupAsync(
        string kind,
        int? id,
        SaveLookupRequest request,
        CancellationToken ct)
    {
        ValidateSlug(request.Slug);
        CommerceRules.Require(!string.IsNullOrWhiteSpace(request.Name), "Name is required.");

        switch (kind)
        {
            case "brands":
            {
                var entity = id is null
                    ? new CommerceBrand()
                    : await db.CommerceBrands.SingleOrDefaultAsync(x => x.Id == id, ct)
                        ?? throw new CommerceException("Brand not found.", 404);
                entity.Name = request.Name.Trim();
                entity.Slug = request.Slug.Trim();
                entity.IsActive = request.IsActive;
                if (id is null) db.CommerceBrands.Add(entity);
                await db.SaveChangesAsync(ct);
                return entity.Id;
            }
            case "vendors":
            {
                var entity = id is null
                    ? new CommerceVendor()
                    : await db.CommerceVendors.SingleOrDefaultAsync(x => x.Id == id, ct)
                        ?? throw new CommerceException("Vendor not found.", 404);
                entity.Name = request.Name.Trim();
                entity.Slug = request.Slug.Trim();
                entity.ContactEmail = NullIfWhiteSpace(request.Email);
                entity.ContactPhone = NullIfWhiteSpace(request.Phone);
                entity.IsActive = request.IsActive;
                if (id is null) db.CommerceVendors.Add(entity);
                await db.SaveChangesAsync(ct);
                return entity.Id;
            }
            case "categories":
            {
                CommerceRules.Require(id is null || request.ParentId != id,
                    "A category cannot be its own parent.");
                if (request.ParentId is int parentId)
                {
                    CommerceRules.Require(await db.ProductCategories.AnyAsync(x => x.Id == parentId, ct),
                        "Parent category not found.", 404);
                    if (id is int existingId)
                    {
                        var descendants = await GetCategoryAndDescendantsAsync(existingId, ct);
                        CommerceRules.Require(!descendants.Contains(parentId), "Category hierarchy would contain a cycle.", 409);
                    }
                }

                var entity = id is null
                    ? new ProductCategory()
                    : await db.ProductCategories.SingleOrDefaultAsync(x => x.Id == id, ct)
                        ?? throw new CommerceException("Category not found.", 404);
                entity.Name = request.Name.Trim();
                entity.Slug = request.Slug.Trim();
                entity.ParentId = request.ParentId;
                entity.SortOrder = request.SortOrder;
                entity.IsActive = request.IsActive;
                if (id is null) db.ProductCategories.Add(entity);
                await db.SaveChangesAsync(ct);
                return entity.Id;
            }
            default:
                throw new CommerceException("Unknown catalog resource.", 404);
        }
    }

    public async Task<int> SaveAttributeDefinitionAsync(
        int? id,
        SaveAttributeDefinitionRequest request,
        CancellationToken ct)
    {
        CommerceRules.Require(!string.IsNullOrWhiteSpace(request.Name), "Attribute name is required.");
        if (request.CategoryId is int categoryId)
            CommerceRules.Require(await db.ProductCategories.AnyAsync(x => x.Id == categoryId, ct), "Category not found.", 404);

        var entity = id is null
            ? new ProductAttributeDefinition()
            : await db.ProductAttributeDefinitions.SingleOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new CommerceException("Attribute not found.", 404);
        entity.Name = request.Name.Trim();
        entity.Unit = NullIfWhiteSpace(request.Unit);
        entity.CategoryId = request.CategoryId;
        entity.IsFilterable = request.IsFilterable;
        entity.IsSearchable = request.IsSearchable;
        if (id is null) db.ProductAttributeDefinitions.Add(entity);
        await db.SaveChangesAsync(ct);
        return entity.Id;
    }

    public async Task<int> SaveCollectionAsync(
        int? id,
        SaveCollectionRequest request,
        CancellationToken ct)
    {
        ValidateSlug(request.Slug);
        CommerceRules.Require(Enum.IsDefined(request.Kind), "Invalid collection type.");
        var distinctProducts = request.ProductIds.Distinct().ToArray();
        var existingCount = await db.CommerceProducts.CountAsync(x => distinctProducts.Contains(x.Id), ct);
        CommerceRules.Require(existingCount == distinctProducts.Length, "One or more products were not found.", 404);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var entity = id is null
            ? new ProductCollection()
            : await db.ProductCollections.SingleOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new CommerceException("Collection not found.", 404);
        entity.Name = request.Name.Trim();
        entity.Slug = request.Slug.Trim();
        entity.Description = request.Description.Trim();
        entity.Kind = request.Kind;
        entity.IsActive = request.IsActive;
        entity.SortOrder = request.SortOrder;
        if (id is null)
        {
            db.ProductCollections.Add(entity);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            await db.ProductCollectionItems.Where(x => x.CollectionId == entity.Id).ExecuteDeleteAsync(ct);
        }

        db.ProductCollectionItems.AddRange(distinctProducts.Select((productId, index) =>
            new ProductCollectionItem { CollectionId = entity.Id, ProductId = productId, SortOrder = index }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return entity.Id;
    }

    public async Task<int> SaveProductAsync(
        int? id,
        SaveProductRequest request,
        CancellationToken ct)
    {
        ValidateSlug(request.Slug);
        CommerceRules.Require(!string.IsNullOrWhiteSpace(request.Name), "Product name is required.");
        CommerceRules.Require(!string.IsNullOrWhiteSpace(request.ProductCode), "Product code is required.");
        CommerceRules.Require(request.Variants.Count > 0, "At least one product variant is required.");
        CommerceRules.Require(id is null || !db.Database.IsSqlServer() ||
            !string.IsNullOrWhiteSpace(request.RowVersion),
            "Product version is required for updates.", 409);
        CommerceRules.Require(request.Variants.Select(x => x.Sku.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == request.Variants.Count,
            "Variant SKUs must be unique.");
        CommerceRules.Require(!request.IsUpcoming || !request.IsPublished || request.AvailableFromUtc is not null,
            "Upcoming published products require an availability date.");

        var referencesValid = await db.CommerceBrands.AnyAsync(x => x.Id == request.BrandId, ct) &&
            await db.CommerceVendors.AnyAsync(x => x.Id == request.VendorId, ct) &&
            await db.ProductCategories.AnyAsync(x => x.Id == request.CategoryId, ct);
        CommerceRules.Require(referencesValid, "Brand, vendor or category not found.", 404);

        var attributeIds = request.Attributes.Select(x => x.DefinitionId).Distinct().ToArray();
        CommerceRules.Require(attributeIds.Length == request.Attributes.Count,
            "Each product attribute can be supplied once.");
        CommerceRules.Require(await db.ProductAttributeDefinitions.CountAsync(x => attributeIds.Contains(x.Id), ct) == attributeIds.Length,
            "One or more attributes were not found.", 404);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var entity = id is null
            ? new CommerceProduct()
            : await db.CommerceProducts.Include(x => x.Variants).SingleOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new CommerceException("Product not found.", 404);

        if (id is not null && !string.IsNullOrWhiteSpace(request.RowVersion))
        {
            try
            {
                db.Entry(entity).Property(x => x.RowVersion).OriginalValue = Convert.FromBase64String(request.RowVersion);
            }
            catch (FormatException)
            {
                throw new CommerceException("Invalid product version.");
            }
        }

        entity.Name = request.Name.Trim();
        entity.Slug = request.Slug.Trim();
        entity.ProductCode = request.ProductCode.Trim();
        entity.Model = request.Model.Trim();
        entity.ShortDescription = request.ShortDescription.Trim();
        entity.Description = request.Description.Trim();
        entity.TechnicalInformation = request.TechnicalInformation.Trim();
        entity.BrandId = request.BrandId;
        entity.VendorId = request.VendorId;
        entity.CategoryId = request.CategoryId;
        entity.IsActive = request.IsActive;
        entity.IsPublished = request.IsPublished;
        entity.IsFeatured = request.IsFeatured;
        entity.IsUpcoming = request.IsUpcoming;
        entity.AvailableFromUtc = request.AvailableFromUtc;
        entity.UpdatedAtUtc = DateTime.UtcNow;

        if (id is null)
            db.CommerceProducts.Add(entity);

        foreach (var variantRequest in request.Variants)
        {
            var variant = variantRequest.Id is int variantId
                ? entity.Variants.SingleOrDefault(x => x.Id == variantId)
                    ?? throw new CommerceException("Product variant not found.", 404)
                : new ProductVariant { Product = entity };
            variant.Name = variantRequest.Name.Trim();
            variant.Sku = variantRequest.Sku.Trim();
            variant.Price = CommerceRules.ValidateMoney(variantRequest.Price, "Variant price");
            variant.Currency = CommerceRules.NormalizeCurrency(variantRequest.Currency);
            CommerceRules.Require(variantRequest.LowStockThreshold is >= 0 and <= 1_000_000,
                "Invalid low-stock threshold.");
            variant.LowStockThreshold = variantRequest.LowStockThreshold;
            variant.IsActive = variantRequest.IsActive;
            if (variantRequest.Id is null) entity.Variants.Add(variant);
        }

        var suppliedVariantIds = request.Variants.Where(x => x.Id.HasValue).Select(x => x.Id!.Value).ToHashSet();
        foreach (var omitted in entity.Variants.Where(x => x.Id > 0 && !suppliedVariantIds.Contains(x.Id)))
            omitted.IsActive = false;

        await db.SaveChangesAsync(ct);
        await db.ProductAttributeValues.Where(x => x.ProductId == entity.Id).ExecuteDeleteAsync(ct);
        db.ProductAttributeValues.AddRange(request.Attributes.Select(x => new ProductAttributeValue
        {
            ProductId = entity.Id,
            AttributeDefinitionId = x.DefinitionId,
            Value = x.Value.Trim()
        }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return entity.Id;
    }

    public async Task<long> SavePromotionAsync(
        long? id,
        SavePromotionRequest request,
        CancellationToken ct)
    {
        CommerceRules.Require((request.ProductId is null) != (request.ProductVariantId is null),
            "Choose either a product or a product variant.");
        CommerceRules.Require(request.DiscountPercent is > 0 and < 100,
            "Discount percentage must be greater than zero and less than 100.");
        CommerceRules.Require(request.EndsAtUtc > request.StartsAtUtc,
            "Promotion end must be after its start.");

        int targetProductId;
        if (request.ProductVariantId is int variantId)
        {
            targetProductId = await db.ProductVariants
                .Where(x => x.Id == variantId)
                .Select(x => x.ProductId)
                .SingleOrDefaultAsync(ct);
            CommerceRules.Require(targetProductId > 0, "Product variant not found.", 404);
        }
        else
        {
            targetProductId = request.ProductId!.Value;
            CommerceRules.Require(await db.CommerceProducts.AnyAsync(x => x.Id == targetProductId, ct),
                "Product not found.", 404);
        }

        var targetVariantIds = await db.ProductVariants
            .Where(x => x.ProductId == targetProductId)
            .Select(x => x.Id)
            .ToListAsync(ct);
        var overlap = await db.ProductPromotions.AnyAsync(x =>
            x.Id != id && x.IsActive && request.IsActive &&
            x.StartsAtUtc < request.EndsAtUtc && request.StartsAtUtc < x.EndsAtUtc &&
            (x.ProductId == targetProductId ||
             x.ProductVariantId != null && targetVariantIds.Contains(x.ProductVariantId.Value)), ct);
        CommerceRules.Require(!overlap, "The promotion overlaps another promotion for this product.", 409);

        var entity = id is null
            ? new ProductPromotion()
            : await db.ProductPromotions.SingleOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new CommerceException("Promotion not found.", 404);
        entity.Name = request.Name.Trim();
        entity.ProductId = request.ProductId;
        entity.ProductVariantId = request.ProductVariantId;
        entity.DiscountPercent = decimal.Round(request.DiscountPercent, 2);
        entity.StartsAtUtc = request.StartsAtUtc;
        entity.EndsAtUtc = request.EndsAtUtc;
        entity.IsActive = request.IsActive;
        if (id is null) db.ProductPromotions.Add(entity);
        await db.SaveChangesAsync(ct);
        return entity.Id;
    }

    public async Task<IReadOnlyList<PromotionItem>> GetPromotionsAsync(bool admin, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return await db.ProductPromotions.AsNoTracking()
            .Where(x => admin || x.IsActive && x.StartsAtUtc <= now && x.EndsAtUtc > now)
            .OrderByDescending(x => x.StartsAtUtc)
            .Take(200)
            .Select(x => new PromotionItem(x.Id, x.Name, x.ProductId, x.ProductVariantId,
                x.DiscountPercent, x.StartsAtUtc, x.EndsAtUtc, x.IsActive))
            .ToListAsync(ct);
    }

    private IQueryable<CommerceProduct> ProductGraph(bool admin)
    {
        var query = db.CommerceProducts.AsNoTracking()
            .AsSplitQuery()
            .Include(x => x.Brand)
            .Include(x => x.Vendor)
            .Include(x => x.Category)
            .Include(x => x.Variants)
            .Include(x => x.Images)
            .Include(x => x.AttributeValues)
                .ThenInclude(x => x.AttributeDefinition)
            .AsQueryable();
        return admin ? query : query.Where(x => x.IsActive && x.IsPublished);
    }

    private async Task<List<ProductPromotion>> ActivePromotionsAsync(
        IEnumerable<int> productIds,
        IEnumerable<int> variantIds,
        DateTime now,
        CancellationToken ct)
    {
        var products = productIds.Distinct().ToArray();
        var variants = variantIds.Distinct().ToArray();
        return await db.ProductPromotions.AsNoTracking()
            .Where(x => x.IsActive && x.StartsAtUtc <= now && x.EndsAtUtc > now &&
                (x.ProductId != null && products.Contains(x.ProductId.Value) ||
                 x.ProductVariantId != null && variants.Contains(x.ProductVariantId.Value)))
            .ToListAsync(ct);
    }

    private static CommerceProductItem ToProductItem(
        CommerceProduct product,
        IReadOnlyList<ProductPromotion> promotions,
        DateTime now)
    {
        var variants = product.Variants
            .OrderBy(x => x.Id)
            .Select(variant =>
            {
                var applicable = promotions.Where(x =>
                    x.ProductVariantId == variant.Id || x.ProductId == product.Id).ToArray();
                CommerceRules.Require(applicable.Length <= 1,
                    "Overlapping promotions must be resolved before this product can be purchased.", 409);
                var promotion = applicable.SingleOrDefault();
                var effective = promotion is null
                    ? variant.Price
                    : CommerceRules.ApplyDiscount(variant.Price, promotion.DiscountPercent);
                return new ProductVariantItem(
                    variant.Id,
                    variant.Name,
                    variant.Sku,
                    variant.Price,
                    effective,
                    variant.Price - effective,
                    variant.Currency,
                    variant.StockQuantity,
                    variant.LowStockThreshold,
                    variant.IsActive,
                    promotion?.EndsAtUtc);
            }).ToArray();

        return new CommerceProductItem(
            product.Id,
            product.Name,
            product.Slug,
            product.ProductCode,
            product.Model,
            product.ShortDescription,
            product.Description,
            product.TechnicalInformation,
            product.BrandId,
            product.Brand.Name,
            product.VendorId,
            product.Vendor.Name,
            product.CategoryId,
            product.Category.Name,
            product.IsActive,
            product.IsPublished,
            product.IsFeatured,
            product.IsUpcoming || product.AvailableFromUtc > now,
            product.AvailableFromUtc,
            variants,
            product.Images.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.SortOrder)
                .Select(x => new ProductImageItem(x.Id, x.AltText, x.IsPrimary, x.SortOrder)).ToArray(),
            product.AttributeValues.OrderBy(x => x.AttributeDefinition.Name)
                .Select(x => new ProductAttributeItem(x.AttributeDefinitionId, x.AttributeDefinition.Name,
                    x.AttributeDefinition.Unit, x.Value, x.AttributeDefinition.IsFilterable)).ToArray(),
            Convert.ToBase64String(product.RowVersion));
    }

    private async Task<int[]> GetCategoryAndDescendantsAsync(int categoryId, CancellationToken ct)
    {
        var rows = await db.ProductCategories.AsNoTracking()
            .Select(x => new { x.Id, x.ParentId })
            .ToListAsync(ct);
        CommerceRules.Require(rows.Any(x => x.Id == categoryId), "Category not found.", 404);
        var result = new HashSet<int> { categoryId };
        var queue = new Queue<int>();
        queue.Enqueue(categoryId);
        while (queue.TryDequeue(out var parent))
        {
            foreach (var child in rows.Where(x => x.ParentId == parent))
            {
                CommerceRules.Require(result.Add(child.Id), "Category hierarchy contains a cycle.", 409);
                queue.Enqueue(child.Id);
            }
        }
        return result.ToArray();
    }

    private static void ValidateSlug(string slug) =>
        CommerceRules.Require(!string.IsNullOrWhiteSpace(slug) && SlugPattern.IsMatch(slug),
            "Use a lowercase URL slug containing letters, numbers and hyphens.");

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
