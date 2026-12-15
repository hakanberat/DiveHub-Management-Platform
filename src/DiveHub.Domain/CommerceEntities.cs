using System.ComponentModel.DataAnnotations;

namespace DiveHub.Domain;

public enum CommerceCollectionKind
{
    Custom = 0,
    NewArrivals = 1,
    Upcoming = 2,
    Featured = 3,
    Promotion = 4
}

public enum InventoryMovementType
{
    Receipt = 1,
    Sale = 2,
    Adjustment = 3,
    CancellationReturn = 4
}

public enum CommerceOrderStatus
{
    PendingPayment = 1,
    Paid = 2,
    Processing = 3,
    Shipped = 4,
    Delivered = 5,
    Cancelled = 6
}

public enum CommercePaymentStatus
{
    Pending = 1,
    Succeeded = 2,
    Failed = 3
}

public enum CommercePaymentMethod
{
    BankTransfer = 1,
    CashOnDelivery = 2,
    LocalTest = 99
}

public enum ProductReviewStatus
{
    Pending = 1,
    Approved = 2,
    Rejected = 3
}

public enum CustomerSupportStatus
{
    Open = 1,
    AwaitingCustomer = 2,
    Resolved = 3
}

public sealed class CommerceBrand
{
    public int Id { get; set; }
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(140)] public string Slug { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public sealed class CommerceVendor
{
    public int Id { get; set; }
    [MaxLength(160)] public string Name { get; set; } = "";
    [MaxLength(180)] public string Slug { get; set; } = "";
    [MaxLength(254)] public string? ContactEmail { get; set; }
    [MaxLength(50)] public string? ContactPhone { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class ProductCategory
{
    public int Id { get; set; }
    public int? ParentId { get; set; }
    public ProductCategory? Parent { get; set; }
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(140)] public string Slug { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class CommerceProduct
{
    public int Id { get; set; }
    public int BrandId { get; set; }
    public CommerceBrand Brand { get; set; } = null!;
    public int VendorId { get; set; }
    public CommerceVendor Vendor { get; set; } = null!;
    public int CategoryId { get; set; }
    public ProductCategory Category { get; set; } = null!;
    [MaxLength(180)] public string Name { get; set; } = "";
    [MaxLength(200)] public string Slug { get; set; } = "";
    [MaxLength(60)] public string ProductCode { get; set; } = "";
    [MaxLength(100)] public string Model { get; set; } = "";
    [MaxLength(400)] public string ShortDescription { get; set; } = "";
    [MaxLength(8000)] public string Description { get; set; } = "";
    [MaxLength(8000)] public string TechnicalInformation { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public bool IsPublished { get; set; }
    public bool IsFeatured { get; set; }
    public bool IsUpcoming { get; set; }
    public DateTime? AvailableFromUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public byte[] RowVersion { get; set; } = [];
    public List<ProductVariant> Variants { get; set; } = [];
    public List<ProductImage> Images { get; set; } = [];
    public List<ProductAttributeValue> AttributeValues { get; set; } = [];
}

public sealed class ProductVariant
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public CommerceProduct Product { get; set; } = null!;
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(60)] public string Sku { get; set; } = "";
    public decimal Price { get; set; }
    [MaxLength(3)] public string Currency { get; set; } = "EUR";
    public int StockQuantity { get; set; }
    public int LowStockThreshold { get; set; }
    public bool IsActive { get; set; } = true;
    public byte[] RowVersion { get; set; } = [];
}

public sealed class ProductImage
{
    public long Id { get; set; }
    public int ProductId { get; set; }
    public CommerceProduct Product { get; set; } = null!;
    [MaxLength(255)] public string FileName { get; set; } = "";
    [MaxLength(500)] public string RelativePath { get; set; } = "";
    [MaxLength(300)] public string AltText { get; set; } = "";
    [MaxLength(100)] public string ContentType { get; set; } = "image/webp";
    public bool IsPrimary { get; set; }
    public int SortOrder { get; set; }
    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class ProductAttributeDefinition
{
    public int Id { get; set; }
    public int? CategoryId { get; set; }
    public ProductCategory? Category { get; set; }
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(40)] public string? Unit { get; set; }
    public bool IsFilterable { get; set; }
    public bool IsSearchable { get; set; }
}

public sealed class ProductAttributeValue
{
    public long Id { get; set; }
    public int ProductId { get; set; }
    public CommerceProduct Product { get; set; } = null!;
    public int AttributeDefinitionId { get; set; }
    public ProductAttributeDefinition AttributeDefinition { get; set; } = null!;
    [MaxLength(300)] public string Value { get; set; } = "";
}

public sealed class ProductCollection
{
    public int Id { get; set; }
    [MaxLength(140)] public string Name { get; set; } = "";
    [MaxLength(160)] public string Slug { get; set; } = "";
    [MaxLength(1000)] public string Description { get; set; } = "";
    public CommerceCollectionKind Kind { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

public sealed class ProductCollectionItem
{
    public int CollectionId { get; set; }
    public ProductCollection Collection { get; set; } = null!;
    public int ProductId { get; set; }
    public CommerceProduct Product { get; set; } = null!;
    public int SortOrder { get; set; }
}

public sealed class ProductPromotion
{
    public long Id { get; set; }
    [MaxLength(160)] public string Name { get; set; } = "";
    public int? ProductId { get; set; }
    public CommerceProduct? Product { get; set; }
    public int? ProductVariantId { get; set; }
    public ProductVariant? ProductVariant { get; set; }
    public decimal DiscountPercent { get; set; }
    public DateTime StartsAtUtc { get; set; }
    public DateTime EndsAtUtc { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class InventoryMovement
{
    public long Id { get; set; }
    public int ProductVariantId { get; set; }
    public ProductVariant ProductVariant { get; set; } = null!;
    public int QuantityDelta { get; set; }
    public int BalanceAfter { get; set; }
    public InventoryMovementType Type { get; set; }
    [MaxLength(300)] public string Reason { get; set; } = "";
    public Guid? PerformedByUserId { get; set; }
    public Guid? OrderId { get; set; }
    [MaxLength(160)] public string OperationKey { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class ShoppingCart
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GuestKey { get; set; }
    public Guid? CustomerUserId { get; set; }
    [MaxLength(3)] public string? Currency { get; set; }
    public long Version { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<ShoppingCartItem> Items { get; set; } = [];
}

public sealed class ShoppingCartItem
{
    public long Id { get; set; }
    public Guid ShoppingCartId { get; set; }
    public ShoppingCart ShoppingCart { get; set; } = null!;
    public int ProductVariantId { get; set; }
    public ProductVariant ProductVariant { get; set; } = null!;
    public int Quantity { get; set; }
}

public sealed class WishlistItem
{
    public long Id { get; set; }
    public Guid CustomerUserId { get; set; }
    public int ProductId { get; set; }
    public CommerceProduct Product { get; set; } = null!;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class CustomerAddress
{
    public int Id { get; set; }
    public Guid CustomerUserId { get; set; }
    [MaxLength(120)] public string Label { get; set; } = "";
    [MaxLength(160)] public string FullName { get; set; } = "";
    [MaxLength(240)] public string AddressLine1 { get; set; } = "";
    [MaxLength(240)] public string? AddressLine2 { get; set; }
    [MaxLength(100)] public string City { get; set; } = "";
    [MaxLength(100)] public string? Region { get; set; }
    [MaxLength(20)] public string PostalCode { get; set; } = "";
    [MaxLength(2)] public string CountryCode { get; set; } = "";
    [MaxLength(50)] public string Phone { get; set; } = "";
}

public sealed class CommerceOrder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(30)] public string Number { get; set; } = "";
    public Guid CustomerUserId { get; set; }
    public Guid IdempotencyKey { get; set; }
    public long CheckoutCartVersion { get; set; }
    public int SourceAddressId { get; set; }
    public CommerceOrderStatus Status { get; set; }
    public decimal Subtotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal Total { get; set; }
    [MaxLength(3)] public string Currency { get; set; } = "EUR";
    [MaxLength(160)] public string ShippingFullName { get; set; } = "";
    [MaxLength(600)] public string ShippingAddress { get; set; } = "";
    [MaxLength(50)] public string ShippingPhone { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? StockReleasedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public List<CommerceOrderItem> Items { get; set; } = [];
    public List<CommerceOrderStatusHistory> StatusHistory { get; set; } = [];
}

public sealed class CommerceOrderItem
{
    public long Id { get; set; }
    public Guid OrderId { get; set; }
    public CommerceOrder Order { get; set; } = null!;
    public int ProductId { get; set; }
    public int ProductVariantId { get; set; }
    [MaxLength(180)] public string ProductName { get; set; } = "";
    public int BrandId { get; set; }
    [MaxLength(120)] public string BrandName { get; set; } = "";
    public int CategoryId { get; set; }
    [MaxLength(120)] public string CategoryName { get; set; } = "";
    [MaxLength(120)] public string VariantName { get; set; } = "";
    [MaxLength(60)] public string Sku { get; set; } = "";
    public int Quantity { get; set; }
    public decimal ListUnitPrice { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    [MaxLength(3)] public string Currency { get; set; } = "EUR";
}

public sealed class CommerceOrderStatusHistory
{
    public long Id { get; set; }
    public Guid OrderId { get; set; }
    public CommerceOrder Order { get; set; } = null!;
    public CommerceOrderStatus Status { get; set; }
    [MaxLength(500)] public string? Note { get; set; }
    public Guid? ChangedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class CommercePayment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public CommerceOrder Order { get; set; } = null!;
    public CommercePaymentMethod Method { get; set; }
    public CommercePaymentStatus Status { get; set; }
    public decimal Amount { get; set; }
    [MaxLength(3)] public string Currency { get; set; } = "EUR";
    [MaxLength(120)] public string? CustomerReference { get; set; }
    [MaxLength(120)] public string? ProviderReference { get; set; }
    public Guid? VerifiedByUserId { get; set; }
    public DateTime? VerifiedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class ShippingCompany
{
    public int Id { get; set; }
    [MaxLength(160)] public string Name { get; set; } = "";
    [MaxLength(254)] public string? Email { get; set; }
    [MaxLength(50)] public string? Phone { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class CommerceShipment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public CommerceOrder Order { get; set; } = null!;
    public int ShippingCompanyId { get; set; }
    public ShippingCompany ShippingCompany { get; set; } = null!;
    [MaxLength(160)] public string ShippingCompanyName { get; set; } = "";
    [MaxLength(120)] public string TrackingNumber { get; set; } = "";
    public DateTime ShippedAtUtc { get; set; }
    public DateTime? DeliveredAtUtc { get; set; }
}

public sealed class ProductReview
{
    public long Id { get; set; }
    public int ProductId { get; set; }
    public CommerceProduct Product { get; set; } = null!;
    public Guid CustomerUserId { get; set; }
    [MaxLength(160)] public string Title { get; set; } = "";
    [MaxLength(4000)] public string Content { get; set; } = "";
    public ProductReviewStatus Status { get; set; } = ProductReviewStatus.Pending;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ModeratedAtUtc { get; set; }
    public Guid? ModeratedByUserId { get; set; }
}

public sealed class CustomerSupportThread
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomerUserId { get; set; }
    [MaxLength(180)] public string Subject { get; set; } = "";
    public CustomerSupportStatus Status { get; set; } = CustomerSupportStatus.Open;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<CustomerSupportMessage> Messages { get; set; } = [];
}

public sealed class CustomerSupportMessage
{
    public long Id { get; set; }
    public Guid ThreadId { get; set; }
    public CustomerSupportThread Thread { get; set; } = null!;
    public Guid AuthorUserId { get; set; }
    public bool IsAdminReply { get; set; }
    [MaxLength(5000)] public string Content { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
