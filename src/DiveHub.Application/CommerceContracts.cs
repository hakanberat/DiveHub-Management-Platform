using System.ComponentModel.DataAnnotations;
using DiveHub.Domain;

namespace DiveHub.Application;

public sealed class CommerceException(
    string message,
    int statusCode = 400) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed record CommercePage<T>(
    IReadOnlyList<T> Items,
    int Total,
    int Page,
    int PageSize);

public sealed record CommerceLookupItem(
    int Id,
    string Name,
    string Slug,
    bool IsActive,
    int? ParentId = null,
    int SortOrder = 0);

public sealed record ProductImageItem(
    long Id,
    string AltText,
    bool IsPrimary,
    int SortOrder);

public sealed record UpdateProductImageRequest(
    [Required, MaxLength(300)] string AltText,
    bool IsPrimary,
    int SortOrder);

public sealed record ProductAttributeItem(
    int DefinitionId,
    string Name,
    string? Unit,
    string Value,
    bool IsFilterable);

public sealed record ProductVariantItem(
    int Id,
    string Name,
    string Sku,
    decimal ListPrice,
    decimal Price,
    decimal DiscountAmount,
    string Currency,
    int Stock,
    int LowStockThreshold,
    bool IsActive,
    DateTime? PromotionEndsAtUtc);

public sealed record CommerceProductItem(
    int Id,
    string Name,
    string Slug,
    string ProductCode,
    string Model,
    string ShortDescription,
    string Description,
    string TechnicalInformation,
    int BrandId,
    string Brand,
    int VendorId,
    string Vendor,
    int CategoryId,
    string Category,
    bool IsActive,
    bool IsPublished,
    bool IsFeatured,
    bool IsUpcoming,
    DateTime? AvailableFromUtc,
    IReadOnlyList<ProductVariantItem> Variants,
    IReadOnlyList<ProductImageItem> Images,
    IReadOnlyList<ProductAttributeItem> Attributes,
    string RowVersion);

public sealed record CommerceProductQuery(
    string? Search = null,
    int? CategoryId = null,
    int? BrandId = null,
    int? CollectionId = null,
    bool? Featured = null,
    bool? Upcoming = null,
    decimal? MinimumPrice = null,
    decimal? MaximumPrice = null,
    string? Currency = null,
    string Sort = "featured",
    int Page = 1,
    int PageSize = 18);

public sealed record SaveProductVariantRequest(
    int? Id,
    [Required, MaxLength(120)] string Name,
    [Required, MaxLength(60)] string Sku,
    decimal Price,
    [Required, MaxLength(3)] string Currency,
    int LowStockThreshold,
    bool IsActive);

public sealed record SaveProductAttributeValueRequest(
    int DefinitionId,
    [Required, MaxLength(300)] string Value);

public sealed record SaveProductRequest(
    [Required, MaxLength(180)] string Name,
    [Required, MaxLength(200)] string Slug,
    [Required, MaxLength(60)] string ProductCode,
    [MaxLength(100)] string Model,
    [Required, MaxLength(400)] string ShortDescription,
    [Required, MaxLength(8000)] string Description,
    [MaxLength(8000)] string TechnicalInformation,
    int BrandId,
    int VendorId,
    int CategoryId,
    bool IsActive,
    bool IsPublished,
    bool IsFeatured,
    bool IsUpcoming,
    DateTime? AvailableFromUtc,
    IReadOnlyList<SaveProductVariantRequest> Variants,
    IReadOnlyList<SaveProductAttributeValueRequest> Attributes,
    string? RowVersion);

public sealed record SaveLookupRequest(
    [Required, MaxLength(160)] string Name,
    [Required, MaxLength(180)] string Slug,
    bool IsActive = true,
    int? ParentId = null,
    int SortOrder = 0,
    [EmailAddress, MaxLength(254)] string? Email = null,
    [MaxLength(50)] string? Phone = null);

public sealed record SaveAttributeDefinitionRequest(
    [Required, MaxLength(120)] string Name,
    [MaxLength(40)] string? Unit,
    int? CategoryId,
    bool IsFilterable,
    bool IsSearchable);

public sealed record SaveCollectionRequest(
    [Required, MaxLength(140)] string Name,
    [Required, MaxLength(160)] string Slug,
    [MaxLength(1000)] string Description,
    CommerceCollectionKind Kind,
    bool IsActive,
    int SortOrder,
    IReadOnlyList<int> ProductIds);

public sealed record SavePromotionRequest(
    [Required, MaxLength(160)] string Name,
    int? ProductId,
    int? ProductVariantId,
    decimal DiscountPercent,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    bool IsActive);

public sealed record PromotionItem(
    long Id,
    string Name,
    int? ProductId,
    int? ProductVariantId,
    decimal DiscountPercent,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    bool IsActive);

public sealed record CartLineItem(
    long Id,
    int ProductId,
    int VariantId,
    string ProductName,
    string ProductSlug,
    string VariantName,
    string Sku,
    decimal ListPrice,
    decimal UnitPrice,
    int Quantity,
    int Stock,
    string Currency,
    long? ImageId)
{
    public decimal Total => UnitPrice * Quantity;
}

public sealed record ShoppingCartItemDto(
    Guid Id,
    long Version,
    IReadOnlyList<CartLineItem> Items)
{
    public int Count => Items.Sum(x => x.Quantity);
    public decimal Total => Items.Sum(x => x.Total);
    public string? Currency => Items.FirstOrDefault()?.Currency;
}

public sealed record AddCartItemRequest(
    [Range(1, int.MaxValue)] int VariantId,
    [Range(1, 99)] int Quantity);

public sealed record UpdateCartItemRequest(
    [Range(1, 99)] int Quantity,
    long ExpectedCartVersion);

public sealed record WishlistProductItem(
    long WishlistItemId,
    CommerceProductItem Product);

public sealed record SaveAddressRequest(
    [Required, MaxLength(120)] string Label,
    [Required, MaxLength(160)] string FullName,
    [Required, MaxLength(240)] string AddressLine1,
    [MaxLength(240)] string? AddressLine2,
    [Required, MaxLength(100)] string City,
    [MaxLength(100)] string? Region,
    [Required, MaxLength(20)] string PostalCode,
    [Required, RegularExpression("^[A-Za-z]{2}$")] string CountryCode,
    [Required, MaxLength(50)] string Phone);

public sealed record CustomerAddressItem(
    int Id,
    string Label,
    string FullName,
    string AddressLine1,
    string? AddressLine2,
    string City,
    string? Region,
    string PostalCode,
    string CountryCode,
    string Phone);

public sealed record CheckoutRequest(
    Guid IdempotencyKey,
    long CartVersion,
    int AddressId);

public sealed record CancelCommerceOrderRequest(
    [property: System.ComponentModel.DataAnnotations.Required]
    [property: System.ComponentModel.DataAnnotations.MaxLength(500)]
    string Reason);

public sealed record OrderLineItem(
    long Id,
    int ProductId,
    int VariantId,
    string ProductName,
    int BrandId,
    string BrandName,
    int CategoryId,
    string CategoryName,
    string VariantName,
    string Sku,
    int Quantity,
    decimal ListUnitPrice,
    decimal UnitPrice,
    decimal DiscountAmount,
    string Currency);

public sealed record OrderHistoryItem(
    CommerceOrderStatus Status,
    string? Note,
    DateTime CreatedAtUtc);

public sealed record PaymentItem(
    Guid Id,
    CommercePaymentMethod Method,
    CommercePaymentStatus Status,
    decimal Amount,
    string Currency,
    string? CustomerReference,
    DateTime CreatedAtUtc);

public sealed record ShipmentItem(
    Guid Id,
    int ShippingCompanyId,
    string ShippingCompanyName,
    string TrackingNumber,
    DateTime ShippedAtUtc,
    DateTime? DeliveredAtUtc);

public sealed record CommerceOrderItemDto(
    Guid Id,
    string Number,
    Guid CustomerUserId,
    CommerceOrderStatus Status,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal Total,
    string Currency,
    string ShippingFullName,
    string ShippingAddress,
    string ShippingPhone,
    DateTime CreatedAtUtc,
    IReadOnlyList<OrderLineItem> Items,
    IReadOnlyList<OrderHistoryItem> History,
    PaymentItem? Payment,
    ShipmentItem? Shipment);

public sealed record CreatePaymentRequest(
    CommercePaymentMethod Method,
    [MaxLength(120)] string? CustomerReference);

public sealed record VerifyPaymentRequest(
    bool Approved,
    [MaxLength(120)] string? ProviderReference);

public sealed record ChangeOrderStatusRequest(
    CommerceOrderStatus Status,
    [MaxLength(500)] string? Note);

public sealed record AdjustInventoryRequest(
    int QuantityDelta,
    [Required, MaxLength(300)] string Reason,
    string OperationKey);

public sealed record InventoryMovementItem(
    long Id,
    int VariantId,
    string ProductName,
    string VariantName,
    string Sku,
    int QuantityDelta,
    int BalanceAfter,
    InventoryMovementType Type,
    string Reason,
    Guid? PerformedByUserId,
    Guid? OrderId,
    DateTime CreatedAtUtc);

public sealed record SaveReviewRequest(
    int ProductId,
    [Required, MaxLength(160)] string Title,
    [Required, MaxLength(4000)] string Content);

public sealed record ProductReviewItem(
    long Id,
    int ProductId,
    string ProductName,
    Guid CustomerUserId,
    string Title,
    string Content,
    ProductReviewStatus Status,
    DateTime CreatedAtUtc);

public sealed record ModerateReviewRequest(
    ProductReviewStatus Status);

public sealed record CreateSupportThreadRequest(
    [Required, MaxLength(180)] string Subject,
    [Required, MaxLength(5000)] string Message);

public sealed record AddSupportMessageRequest(
    [Required, MaxLength(5000)] string Message);

public sealed record SupportMessageItem(
    long Id,
    Guid AuthorUserId,
    bool IsAdminReply,
    string Content,
    DateTime CreatedAtUtc);

public sealed record SupportThreadItem(
    Guid Id,
    Guid CustomerUserId,
    string Subject,
    CustomerSupportStatus Status,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    IReadOnlyList<SupportMessageItem> Messages);

public sealed record ChangeSupportStatusRequest(CustomerSupportStatus Status);

public sealed record SaveShippingCompanyRequest(
    [Required, MaxLength(160)] string Name,
    [EmailAddress, MaxLength(254)] string? Email,
    [MaxLength(50)] string? Phone,
    bool IsActive);

public sealed record ShippingCompanyItem(
    int Id,
    string Name,
    string? Email,
    string? Phone,
    bool IsActive);

public sealed record CreateShipmentRequest(
    int ShippingCompanyId,
    [Required, MaxLength(120)] string TrackingNumber,
    DateTime? ShippedAtUtc);

public sealed record CurrencyTotal(string Currency, decimal Amount);

public sealed record TopProductItem(
    int ProductId,
    string ProductName,
    int Quantity,
    string Currency,
    decimal Amount);

public sealed record DimensionSalesItem(
    int Id,
    string Name,
    string Currency,
    int Quantity,
    decimal Amount);

public sealed record CommerceDashboardItem(
    int OrderCount,
    IReadOnlyDictionary<CommerceOrderStatus, int> OrdersByStatus,
    IReadOnlyList<CurrencyTotal> RealizedPayments,
    int OutOfStockVariantCount,
    int LowStockVariantCount,
    int PendingReviewCount,
    int OpenSupportCount,
    IReadOnlyList<TopProductItem> TopProducts,
    IReadOnlyList<DimensionSalesItem> CategorySales,
    IReadOnlyList<DimensionSalesItem> BrandSales);

public static class CommerceRules
{
    public static readonly string[] SupportedCurrencies = ["TRY", "USD", "EUR", "GBP"];

    public static void Require(bool condition, string message, int statusCode = 400)
    {
        if (!condition)
            throw new CommerceException(message, statusCode);
    }

    public static string NormalizeCurrency(string value)
    {
        var normalized = value.Trim().ToUpperInvariant();
        Require(SupportedCurrencies.Contains(normalized), "Unsupported currency.");
        return normalized;
    }

    public static decimal ValidateMoney(decimal value, string field)
    {
        Require(value > 0 && value <= 99_999_999m && decimal.Round(value, 2) == value,
            $"{field} must be positive with at most two decimal places.");
        return value;
    }

    public static decimal ApplyDiscount(decimal price, decimal percentage) =>
        decimal.Round(price * (1m - percentage / 100m), 2, MidpointRounding.AwayFromZero);

    public static bool CanTransition(CommerceOrderStatus current, CommerceOrderStatus target) =>
        (current, target) is
            (CommerceOrderStatus.Paid, CommerceOrderStatus.Processing) or
            (CommerceOrderStatus.Processing, CommerceOrderStatus.Shipped) or
            (CommerceOrderStatus.Shipped, CommerceOrderStatus.Delivered);
}

public interface ICommerceService
{
    Task<CommercePage<CommerceProductItem>> GetProductsAsync(CommerceProductQuery query, bool admin, CancellationToken ct);
    Task<CommerceProductItem> GetProductAsync(string idOrSlug, bool admin, CancellationToken ct);
    Task<IReadOnlyList<CommerceLookupItem>> GetLookupsAsync(string kind, bool admin, CancellationToken ct);
    Task<int> SaveLookupAsync(string kind, int? id, SaveLookupRequest request, CancellationToken ct);
    Task<int> SaveAttributeDefinitionAsync(int? id, SaveAttributeDefinitionRequest request, CancellationToken ct);
    Task<int> SaveCollectionAsync(int? id, SaveCollectionRequest request, CancellationToken ct);
    Task<int> SaveProductAsync(int? id, SaveProductRequest request, CancellationToken ct);
    Task<long> SavePromotionAsync(long? id, SavePromotionRequest request, CancellationToken ct);
    Task<IReadOnlyList<PromotionItem>> GetPromotionsAsync(bool admin, CancellationToken ct);
    Task<ShoppingCartItemDto> GetCartAsync(Guid guestKey, Guid? userId, CancellationToken ct);
    Task<ShoppingCartItemDto> AddCartItemAsync(Guid guestKey, Guid? userId, AddCartItemRequest request, CancellationToken ct);
    Task<ShoppingCartItemDto> UpdateCartItemAsync(Guid guestKey, Guid? userId, long lineId, UpdateCartItemRequest request, CancellationToken ct);
    Task<ShoppingCartItemDto> RemoveCartItemAsync(Guid guestKey, Guid? userId, long lineId, long expectedCartVersion, CancellationToken ct);
    Task MergeCartAsync(Guid guestKey, Guid userId, CancellationToken ct);
    Task<IReadOnlyList<WishlistProductItem>> GetWishlistAsync(Guid userId, CancellationToken ct);
    Task AddWishlistAsync(Guid userId, int productId, CancellationToken ct);
    Task RemoveWishlistAsync(Guid userId, int productId, CancellationToken ct);
    Task<ShoppingCartItemDto> MoveWishlistToCartAsync(Guid userId, Guid guestKey, int productId, int variantId, CancellationToken ct);
    Task<ShoppingCartItemDto> MoveCartItemToWishlistAsync(Guid userId, Guid guestKey, long lineId, long expectedCartVersion, CancellationToken ct);
    Task<IReadOnlyList<CustomerAddressItem>> GetAddressesAsync(Guid userId, CancellationToken ct);
    Task<int> SaveAddressAsync(Guid userId, int? id, SaveAddressRequest request, CancellationToken ct);
    Task DeleteAddressAsync(Guid userId, int id, CancellationToken ct);
    Task<CommerceOrderItemDto> CheckoutAsync(Guid userId, Guid guestKey, CheckoutRequest request, CancellationToken ct);
    Task<IReadOnlyList<CommerceOrderItemDto>> GetOrdersAsync(Guid? userId, CancellationToken ct);
    Task<CommerceOrderItemDto> GetOrderAsync(Guid orderId, Guid? userId, CancellationToken ct);
    Task CancelOrderAsync(Guid orderId, Guid userId, string reason, CancellationToken ct);
    Task<PaymentItem> CreatePaymentAsync(Guid orderId, Guid userId, CreatePaymentRequest request, bool localTestAllowed, CancellationToken ct);
    Task<PaymentItem> VerifyPaymentAsync(Guid paymentId, Guid adminUserId, VerifyPaymentRequest request, CancellationToken ct);
    Task<PaymentItem> ConfirmTestPaymentAsync(Guid paymentId, Guid userId, bool approved, CancellationToken ct);
    Task ChangeOrderStatusAsync(Guid orderId, Guid adminUserId, ChangeOrderStatusRequest request, CancellationToken ct);
    Task<ShipmentItem> CreateShipmentAsync(Guid orderId, Guid adminUserId, CreateShipmentRequest request, CancellationToken ct);
    Task<int> SaveShippingCompanyAsync(int? id, SaveShippingCompanyRequest request, CancellationToken ct);
    Task<IReadOnlyList<ShippingCompanyItem>> GetShippingCompaniesAsync(bool admin, CancellationToken ct);
    Task<InventoryMovementItem> AdjustInventoryAsync(int variantId, Guid adminUserId, AdjustInventoryRequest request, CancellationToken ct);
    Task<IReadOnlyList<InventoryMovementItem>> GetInventoryMovementsAsync(int? variantId, int pageSize, CancellationToken ct);
    Task<IReadOnlyList<ProductReviewItem>> GetReviewsAsync(int? productId, Guid? userId, bool admin, CancellationToken ct);
    Task<long> CreateReviewAsync(Guid userId, SaveReviewRequest request, CancellationToken ct);
    Task ModerateReviewAsync(long reviewId, Guid adminUserId, ModerateReviewRequest request, CancellationToken ct);
    Task<IReadOnlyList<SupportThreadItem>> GetSupportThreadsAsync(Guid? userId, CancellationToken ct);
    Task<Guid> CreateSupportThreadAsync(Guid userId, CreateSupportThreadRequest request, CancellationToken ct);
    Task AddSupportMessageAsync(Guid threadId, Guid actorUserId, bool isAdmin, AddSupportMessageRequest request, CancellationToken ct);
    Task ChangeSupportStatusAsync(Guid threadId, ChangeSupportStatusRequest request, CancellationToken ct);
    Task<CommerceDashboardItem> GetDashboardAsync(DateTime? fromUtc, DateTime? toUtc, CancellationToken ct);
}

public interface ICommerceNotificationService
{
    Task QueueCommerceAsync(
        Guid recipientId,
        CustomerNotificationKind kind,
        string deduplicationKey,
        string title,
        string message,
        CancellationToken ct);
}
