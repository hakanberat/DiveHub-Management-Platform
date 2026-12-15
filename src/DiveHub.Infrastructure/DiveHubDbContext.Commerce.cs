using DiveHub.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiveHub.Infrastructure;

public sealed partial class DiveHubDbContext
{
    private void ConfigureCommerce(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CommerceBrand>(b =>
        {
            b.Property(x => x.Name).IsRequired();
            b.Property(x => x.Slug).IsRequired();
            b.HasIndex(x => x.Name).IsUnique();
            b.HasIndex(x => x.Slug).IsUnique();
        });

        modelBuilder.Entity<CommerceVendor>(b =>
        {
            b.Property(x => x.Name).IsRequired();
            b.Property(x => x.Slug).IsRequired();
            b.HasIndex(x => x.Slug).IsUnique();
        });

        modelBuilder.Entity<ProductCategory>(b =>
        {
            b.Property(x => x.Name).IsRequired();
            b.Property(x => x.Slug).IsRequired();
            b.HasIndex(x => x.Slug).IsUnique();
            b.HasOne(x => x.Parent)
                .WithMany()
                .HasForeignKey(x => x.ParentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CommerceProduct>(b =>
        {
            b.Property(x => x.Name).IsRequired();
            b.Property(x => x.Slug).IsRequired();
            b.Property(x => x.ProductCode).IsRequired();
            ConfigureRowVersion(b.Property(x => x.RowVersion));
            b.HasIndex(x => x.Slug).IsUnique();
            b.HasIndex(x => x.ProductCode).IsUnique();
            b.HasIndex(x => new { x.IsPublished, x.IsActive, x.CategoryId, x.BrandId });
            b.HasOne(x => x.Brand).WithMany().HasForeignKey(x => x.BrandId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(x => x.Vendor).WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProductVariant>(b =>
        {
            b.Property(x => x.Name).IsRequired();
            b.Property(x => x.Sku).IsRequired();
            b.Property(x => x.Price).HasPrecision(18, 2);
            b.Property(x => x.Currency).IsFixedLength().IsRequired();
            ConfigureRowVersion(b.Property(x => x.RowVersion));
            b.HasIndex(x => x.Sku).IsUnique();
            b.HasIndex(x => new { x.ProductId, x.IsActive });
            b.HasOne(x => x.Product).WithMany(x => x.Variants).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
            b.ToTable(t =>
            {
                t.HasCheckConstraint("CK_ProductVariants_Price", "[Price] > 0");
                t.HasCheckConstraint("CK_ProductVariants_Stock", "[StockQuantity] >= 0");
                t.HasCheckConstraint("CK_ProductVariants_LowStock", "[LowStockThreshold] >= 0");
            });
        });

        modelBuilder.Entity<ProductImage>(b =>
        {
            b.Property(x => x.FileName).IsRequired();
            b.Property(x => x.RelativePath).IsRequired();
            b.Property(x => x.AltText).IsRequired();
            b.Property(x => x.ContentType).IsRequired();
            b.HasIndex(x => new { x.ProductId, x.SortOrder });
            b.HasIndex(x => x.ProductId)
                .IsUnique()
                .HasFilter(Database.IsSqlServer()
                    ? "[IsPrimary] = CAST(1 AS bit)"
                    : "\"IsPrimary\" = 1");
            b.HasOne(x => x.Product).WithMany(x => x.Images).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProductAttributeDefinition>(b =>
        {
            b.Property(x => x.Name).IsRequired();
            b.HasIndex(x => new { x.CategoryId, x.Name }).IsUnique();
            b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProductAttributeValue>(b =>
        {
            b.Property(x => x.Value).IsRequired();
            b.HasIndex(x => new { x.ProductId, x.AttributeDefinitionId }).IsUnique();
            b.HasOne(x => x.Product).WithMany(x => x.AttributeValues).HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.AttributeDefinition).WithMany().HasForeignKey(x => x.AttributeDefinitionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProductCollection>(b =>
        {
            b.Property(x => x.Name).IsRequired();
            b.Property(x => x.Slug).IsRequired();
            b.HasIndex(x => x.Slug).IsUnique();
        });

        modelBuilder.Entity<ProductCollectionItem>(b =>
        {
            b.HasKey(x => new { x.CollectionId, x.ProductId });
            b.HasOne(x => x.Collection).WithMany().HasForeignKey(x => x.CollectionId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProductPromotion>(b =>
        {
            b.Property(x => x.Name).IsRequired();
            b.Property(x => x.DiscountPercent).HasPrecision(5, 2);
            b.HasIndex(x => new { x.IsActive, x.StartsAtUtc, x.EndsAtUtc });
            b.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.ProductVariant).WithMany().HasForeignKey(x => x.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
            var discountColumn = Database.IsSqlServer()
                ? "[DiscountPercent]"
                : "CAST([DiscountPercent] AS REAL)";
            b.ToTable(t =>
            {
                t.HasCheckConstraint("CK_ProductPromotions_Target", "([ProductId] IS NOT NULL AND [ProductVariantId] IS NULL) OR ([ProductId] IS NULL AND [ProductVariantId] IS NOT NULL)");
                t.HasCheckConstraint("CK_ProductPromotions_Discount", $"{discountColumn} > 0 AND {discountColumn} < 100");
                t.HasCheckConstraint("CK_ProductPromotions_Dates", "[EndsAtUtc] > [StartsAtUtc]");
            });
        });

        modelBuilder.Entity<InventoryMovement>(b =>
        {
            b.Property(x => x.Reason).IsRequired();
            b.Property(x => x.OperationKey).IsRequired();
            b.HasIndex(x => x.OperationKey).IsUnique();
            b.HasIndex(x => new { x.ProductVariantId, x.CreatedAtUtc });
            b.HasOne(x => x.ProductVariant).WithMany().HasForeignKey(x => x.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.PerformedByUserId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<CommerceOrder>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint("CK_InventoryMovements_NonZero", "[QuantityDelta] <> 0"));
        });

        modelBuilder.Entity<ShoppingCart>(b =>
        {
            b.HasIndex(x => x.GuestKey).IsUnique();
            b.HasIndex(x => x.CustomerUserId)
                .IsUnique()
                .HasFilter(Database.IsSqlServer()
                    ? "[CustomerUserId] IS NOT NULL"
                    : "\"CustomerUserId\" IS NOT NULL");
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.CustomerUserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ShoppingCartItem>(b =>
        {
            b.HasIndex(x => new { x.ShoppingCartId, x.ProductVariantId }).IsUnique();
            b.HasOne(x => x.ShoppingCart).WithMany(x => x.Items).HasForeignKey(x => x.ShoppingCartId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.ProductVariant).WithMany().HasForeignKey(x => x.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint("CK_ShoppingCartItems_Quantity", "[Quantity] >= 1 AND [Quantity] <= 99"));
        });

        modelBuilder.Entity<WishlistItem>(b =>
        {
            b.HasIndex(x => new { x.CustomerUserId, x.ProductId }).IsUnique();
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.CustomerUserId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CustomerAddress>(b =>
        {
            b.Property(x => x.FullName).IsRequired();
            b.Property(x => x.AddressLine1).IsRequired();
            b.Property(x => x.City).IsRequired();
            b.Property(x => x.PostalCode).IsRequired();
            b.Property(x => x.CountryCode).IsFixedLength().IsRequired();
            b.Property(x => x.Phone).IsRequired();
            b.HasIndex(x => x.CustomerUserId);
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.CustomerUserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CommerceOrder>(b =>
        {
            b.Property(x => x.Number).IsRequired();
            b.Property(x => x.Subtotal).HasPrecision(18, 2);
            b.Property(x => x.DiscountTotal).HasPrecision(18, 2);
            b.Property(x => x.Total).HasPrecision(18, 2);
            b.Property(x => x.Currency).IsFixedLength().IsRequired();
            ConfigureRowVersion(b.Property(x => x.RowVersion));
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => new { x.CustomerUserId, x.IdempotencyKey }).IsUnique();
            b.HasIndex(x => new { x.CustomerUserId, x.CreatedAtUtc });
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.CustomerUserId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t =>
            {
                t.HasCheckConstraint("CK_CommerceOrders_Subtotal", "[Subtotal] > 0");
                t.HasCheckConstraint("CK_CommerceOrders_Total", "[Total] > 0 AND [DiscountTotal] >= 0");
            });
        });

        modelBuilder.Entity<CommerceOrderItem>(b =>
        {
            b.Property(x => x.BrandName).IsRequired();
            b.Property(x => x.CategoryName).IsRequired();
            b.Property(x => x.ListUnitPrice).HasPrecision(18, 2);
            b.Property(x => x.UnitPrice).HasPrecision(18, 2);
            b.Property(x => x.DiscountAmount).HasPrecision(18, 2);
            b.Property(x => x.Currency).IsFixedLength().IsRequired();
            b.HasIndex(x => x.OrderId);
            b.HasOne(x => x.Order).WithMany(x => x.Items).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CommerceOrderStatusHistory>(b =>
        {
            b.HasIndex(x => new { x.OrderId, x.CreatedAtUtc });
            b.HasOne(x => x.Order).WithMany(x => x.StatusHistory).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ChangedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CommercePayment>(b =>
        {
            b.Property(x => x.Amount).HasPrecision(18, 2);
            b.Property(x => x.Currency).IsFixedLength().IsRequired();
            b.HasIndex(x => x.OrderId).IsUnique();
            b.HasOne(x => x.Order).WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.VerifiedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ShippingCompany>(b =>
        {
            b.Property(x => x.Name).IsRequired();
            b.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<CommerceShipment>(b =>
        {
            b.Property(x => x.ShippingCompanyName).IsRequired();
            b.Property(x => x.TrackingNumber).IsRequired();
            b.HasIndex(x => x.OrderId).IsUnique();
            b.HasOne(x => x.Order).WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne(x => x.ShippingCompany).WithMany().HasForeignKey(x => x.ShippingCompanyId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProductReview>(b =>
        {
            b.Property(x => x.Title).IsRequired();
            b.Property(x => x.Content).IsRequired();
            b.HasIndex(x => new { x.CustomerUserId, x.ProductId }).IsUnique();
            b.HasIndex(x => new { x.ProductId, x.Status, x.CreatedAtUtc });
            b.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.CustomerUserId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ModeratedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CustomerSupportThread>(b =>
        {
            b.Property(x => x.Subject).IsRequired();
            b.HasIndex(x => new { x.CustomerUserId, x.UpdatedAtUtc });
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.CustomerUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CustomerSupportMessage>(b =>
        {
            b.Property(x => x.Content).IsRequired();
            b.HasIndex(x => new { x.ThreadId, x.CreatedAtUtc });
            b.HasOne(x => x.Thread).WithMany(x => x.Messages).HasForeignKey(x => x.ThreadId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private void ConfigureRowVersion(PropertyBuilder<byte[]> property)
    {
        if (Database.IsSqlServer())
            property.IsRowVersion();
        else
            property.IsConcurrencyToken().ValueGeneratedNever();
    }
}
