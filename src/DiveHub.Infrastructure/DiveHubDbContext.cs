using DiveHub.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace DiveHub.Infrastructure;

public sealed partial class DiveHubDbContext(
    DbContextOptions<DiveHubDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<SiteSettings> SiteSettings => Set<SiteSettings>();
    public DbSet<DiveSite> DiveSites => Set<DiveSite>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<Boat> Boats => Set<Boat>();
    public DbSet<StaffMember> StaffMembers => Set<StaffMember>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<DiveEvent> DiveEvents => Set<DiveEvent>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
    public DbSet<DiveLogEntry> DiveLogEntries => Set<DiveLogEntry>();

    public DbSet<CustomerNotification> CustomerNotifications =>
        Set<CustomerNotification>();
    public DbSet<DeviceRegistration> DeviceRegistrations =>
        Set<DeviceRegistration>();
    public DbSet<PushDelivery> PushDeliveries => Set<PushDelivery>();
    public DbSet<CommerceBrand> CommerceBrands => Set<CommerceBrand>();
    public DbSet<CommerceVendor> CommerceVendors => Set<CommerceVendor>();
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
    public DbSet<CommerceProduct> CommerceProducts => Set<CommerceProduct>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<ProductAttributeDefinition> ProductAttributeDefinitions => Set<ProductAttributeDefinition>();
    public DbSet<ProductAttributeValue> ProductAttributeValues => Set<ProductAttributeValue>();
    public DbSet<ProductCollection> ProductCollections => Set<ProductCollection>();
    public DbSet<ProductCollectionItem> ProductCollectionItems => Set<ProductCollectionItem>();
    public DbSet<ProductPromotion> ProductPromotions => Set<ProductPromotion>();
    public DbSet<InventoryMovement> InventoryMovements => Set<InventoryMovement>();
    public DbSet<ShoppingCart> ShoppingCarts => Set<ShoppingCart>();
    public DbSet<ShoppingCartItem> ShoppingCartItems => Set<ShoppingCartItem>();
    public DbSet<WishlistItem> WishlistItems => Set<WishlistItem>();
    public DbSet<CustomerAddress> CustomerAddresses => Set<CustomerAddress>();
    public DbSet<CommerceOrder> CommerceOrders => Set<CommerceOrder>();
    public DbSet<CommerceOrderItem> CommerceOrderItems => Set<CommerceOrderItem>();
    public DbSet<CommerceOrderStatusHistory> CommerceOrderStatusHistory => Set<CommerceOrderStatusHistory>();
    public DbSet<CommercePayment> CommercePayments => Set<CommercePayment>();
    public DbSet<ShippingCompany> ShippingCompanies => Set<ShippingCompany>();
    public DbSet<CommerceShipment> CommerceShipments => Set<CommerceShipment>();
    public DbSet<ProductReview> ProductReviews => Set<ProductReview>();
    public DbSet<CustomerSupportThread> CustomerSupportThreads => Set<CustomerSupportThread>();
    public DbSet<CustomerSupportMessage> CustomerSupportMessages => Set<CustomerSupportMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<IdentityUserLogin<Guid>>(b =>
        {
            b.Property(x => x.LoginProvider).HasMaxLength(128);
            b.Property(x => x.ProviderKey).HasMaxLength(128);
        });

        modelBuilder.Entity<IdentityUserToken<Guid>>(b =>
        {
            b.Property(x => x.LoginProvider).HasMaxLength(128);
            b.Property(x => x.Name).HasMaxLength(128);
        });

        modelBuilder.Entity<ApplicationUser>(b =>
        {
            b.Property(x => x.IsActive).HasDefaultValue(true);
        });

        modelBuilder.Entity<DiveLogEntry>(b =>
        {
            b.Property(x => x.DiveDate).HasColumnType("date");
            b.Property(x => x.EntryTime).HasColumnType("time");
            b.Property(x => x.ExitTime).HasColumnType("time");
            b.Property(x => x.DiveSite).HasMaxLength(200).IsRequired();
            b.Property(x => x.Location).HasMaxLength(200);
            b.Property(x => x.MaxDepthMeters).HasPrecision(5, 2);
            b.Property(x => x.WaterTemperatureCelsius).HasPrecision(4, 1);
            b.Property(x => x.VisibilityMeters).HasPrecision(6, 1);
            b.Property(x => x.SuitThicknessMm).HasPrecision(4, 1);
            b.Property(x => x.WeightKg).HasPrecision(5, 1);
            b.Property(x => x.GasMixture).HasMaxLength(80);
            b.Property(x => x.SuitType).HasMaxLength(80);
            b.Property(x => x.SuitLength).HasMaxLength(80);
            b.Property(x => x.EquipmentConfiguration).HasMaxLength(2000);
            b.Property(x => x.DiveBuddy).HasMaxLength(200);
            b.Property(x => x.DiveInstructor).HasMaxLength(200);
            b.Property(x => x.DiveConditions).HasMaxLength(1000);
            b.Property(x => x.Notes).HasMaxLength(4000);
            b.Property(x => x.RowVersion).IsRowVersion();

            b.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => new { x.UserId, x.DiveNumber }).IsUnique();
            b.HasIndex(x => new { x.UserId, x.DiveDate });

            b.ToTable(t =>
            {
                t.HasCheckConstraint("CK_DiveLogEntries_DiveNumber", "[DiveNumber] > 0");
                t.HasCheckConstraint("CK_DiveLogEntries_MaxDepth", "[MaxDepthMeters] >= 0 AND [MaxDepthMeters] <= 400");
                t.HasCheckConstraint("CK_DiveLogEntries_BottomTime", "[BottomTimeMinutes] > 0 AND [BottomTimeMinutes] <= 1440");
                t.HasCheckConstraint("CK_DiveLogEntries_SurfaceInterval", "[SurfaceIntervalMinutes] IS NULL OR ([SurfaceIntervalMinutes] >= 0 AND [SurfaceIntervalMinutes] <= 10080)");
                t.HasCheckConstraint("CK_DiveLogEntries_WaterTemperature", "[WaterTemperatureCelsius] IS NULL OR ([WaterTemperatureCelsius] >= -5 AND [WaterTemperatureCelsius] <= 60)");
                t.HasCheckConstraint("CK_DiveLogEntries_Visibility", "[VisibilityMeters] IS NULL OR ([VisibilityMeters] >= 0 AND [VisibilityMeters] <= 1000)");
                t.HasCheckConstraint("CK_DiveLogEntries_CylinderPressure", "([CylinderStartPressureBar] IS NULL OR ([CylinderStartPressureBar] >= 0 AND [CylinderStartPressureBar] <= 500)) AND ([CylinderEndPressureBar] IS NULL OR ([CylinderEndPressureBar] >= 0 AND [CylinderEndPressureBar] <= 500)) AND ([CylinderStartPressureBar] IS NULL OR [CylinderEndPressureBar] IS NULL OR [CylinderEndPressureBar] <= [CylinderStartPressureBar])");
                t.HasCheckConstraint("CK_DiveLogEntries_SuitThickness", "[SuitThicknessMm] IS NULL OR ([SuitThicknessMm] >= 0 AND [SuitThicknessMm] <= 30)");
                t.HasCheckConstraint("CK_DiveLogEntries_Weight", "[WeightKg] IS NULL OR ([WeightKg] >= 0 AND [WeightKg] <= 300)");
            });
        });

        modelBuilder.Entity<SiteSettings>(b =>
        {
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Description).HasMaxLength(4000);
            b.Property(x => x.Address).HasMaxLength(500);
            b.Property(x => x.Phone).HasMaxLength(50);
            b.Property(x => x.WhatsApp).HasMaxLength(50);
            b.Property(x => x.Email).HasMaxLength(254);
            b.Property(x => x.Website).HasMaxLength(300);
            b.Property(x => x.Latitude).HasPrecision(9, 6);
            b.Property(x => x.Longitude).HasPrecision(9, 6);

            b.HasData(new SiteSettings
            {
                Id = 1,
                Name = "Dive Hub"
            });
        });

        modelBuilder.Entity<DiveSite>(b =>
        {
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Description).HasMaxLength(4000);
            b.Property(x => x.Latitude).HasPrecision(9, 6);
            b.Property(x => x.Longitude).HasPrecision(9, 6);
        });

        modelBuilder.Entity<Activity>(b =>
        {
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Description).HasMaxLength(4000);
            b.Property(x => x.Price).HasPrecision(18, 2);
            b.Property(x => x.Currency).HasMaxLength(3);
            b.Property(x => x.RequiresBoat).HasDefaultValue(false);
        });

        modelBuilder.Entity<Boat>(b =>
        {
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
        });

        modelBuilder.Entity<StaffMember>(b =>
        {
            b.Property(x => x.FullName).HasMaxLength(200).IsRequired();
            b.Property(x => x.Biography).HasMaxLength(4000);
            b.Property(x => x.CertificationAgency).HasMaxLength(100);
            b.Property(x => x.CertificationNumber).HasMaxLength(100);

            b.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasIndex(x => x.UserId)
                .IsUnique()
                .HasFilter("[UserId] IS NOT NULL");
        });

        modelBuilder.Entity<Reservation>(b =>
        {
            b.Property(x => x.ActivityDate).HasColumnType("date");

            b.Property(x => x.Status).IsConcurrencyToken();

            b.Property(x => x.Currency).HasMaxLength(3);
            b.Property(x => x.UnitPrice).HasPrecision(18, 2);
            b.Property(x => x.TotalPrice).HasPrecision(18, 2);
            b.Property(x => x.CustomerNotes).HasMaxLength(2000);
            b.Property(x => x.StatusReason).HasMaxLength(1000);

            b.Property(x => x.CustomerFullName).HasMaxLength(160);
            b.Property(x => x.ContactEmail).HasMaxLength(254);
            b.Property(x => x.ContactPhone).HasMaxLength(50);
            b.Property(x => x.ContactWhatsApp).HasMaxLength(50);

            b.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.CustomerUserId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne<Activity>()
                .WithMany()
                .HasForeignKey(x => x.ActivityId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne<Boat>()
                .WithMany()
                .HasForeignKey(x => x.BoatId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(x => x.InstructorId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasIndex(x => new { x.BoatId, x.ActivityDate })
                .IsUnique()
                .HasFilter(
                    "[BoatId] IS NOT NULL AND [Status] IN (1, 2)");

            b.HasIndex(x => new { x.InstructorId, x.ActivityDate })
                .IsUnique()
                .HasFilter(
                    "[InstructorId] IS NOT NULL AND [Status] IN (1, 2)");
        });

        modelBuilder.Entity<CustomerNotification>(b =>
        {
            b.Property(x => x.Title)
                .HasMaxLength(200)
                .IsRequired();

            b.Property(x => x.Message)
                .HasMaxLength(2000)
                .IsRequired();

            b.Property(x => x.DeduplicationKey)
                .HasMaxLength(160);

            b.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.CustomerUserId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne<Reservation>()
                .WithMany()
                .HasForeignKey(x => x.ReservationId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasIndex(x => new
            {
                x.CustomerUserId,
                x.ReadAtUtc,
                x.CreatedAtUtc
            });

            b.HasIndex(x => new
            {
                x.CustomerUserId,
                x.ReservationId,
                x.Kind
            })
            .IsUnique()
            .HasFilter("[ReservationId] IS NOT NULL");

            b.HasIndex(x => x.DeduplicationKey)
                .IsUnique()
                .HasFilter(Database.IsSqlServer()
                    ? "[DeduplicationKey] IS NOT NULL"
                    : "\"DeduplicationKey\" IS NOT NULL");
        });

        modelBuilder.Entity<DeviceRegistration>(b =>
        {
            b.Property(x => x.InstallationId).HasMaxLength(100).IsRequired();
            var tokenProperty = b.Property(x => x.Token)
                .HasMaxLength(4096)
                .IsRequired();
            var tokenHashProperty = b.Property(x => x.TokenHash)
                .HasMaxLength(32)
                .IsFixedLength()
                .IsRequired();

            if (Database.IsSqlServer())
            {
                tokenProperty.HasColumnType("nvarchar(max)");
                tokenHashProperty.HasColumnType("binary(32)");
            }

            b.Property(x => x.Platform).HasMaxLength(30).IsRequired();

            b.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => x.InstallationId).IsUnique();
            var tokenHashIndex = b.HasIndex(x => x.TokenHash).IsUnique();
            tokenHashIndex.HasFilter(Database.IsSqlServer()
                ? "[IsActive] = CAST(1 AS bit)"
                : "\"IsActive\" = 1");
            b.HasIndex(x => new { x.UserId, x.IsActive });
        });

        modelBuilder.Entity<PushDelivery>(b =>
        {
            b.Property(x => x.LastError).HasMaxLength(1000);

            b.HasOne(x => x.Notification)
                .WithMany()
                .HasForeignKey(x => x.NotificationId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.DeviceRegistration)
                .WithMany()
                .HasForeignKey(x => x.DeviceRegistrationId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasIndex(x => new
            {
                x.NotificationId,
                x.DeviceRegistrationId
            }).IsUnique();

            b.HasIndex(x => new { x.Status, x.NextAttemptAtUtc });
        });

        modelBuilder.Entity<DiveEvent>(b =>
        {
            b.Property(x => x.Title).HasMaxLength(200).IsRequired();
            b.Property(x => x.Description).HasMaxLength(4000);
        });

        modelBuilder.Entity<MediaAsset>(b =>
        {
            b.Property(x => x.FileName).HasMaxLength(255);
            b.Property(x => x.RelativePath).HasMaxLength(500);
            b.Property(x => x.AltText).HasMaxLength(300);
            b.Property(x => x.ContentType).HasMaxLength(100);

            b.HasOne<DiveSite>()
                .WithMany()
                .HasForeignKey(x => x.DiveSiteId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne<Activity>()
                .WithMany()
                .HasForeignKey(x => x.ActivityId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne<StaffMember>()
                .WithMany()
                .HasForeignKey(x => x.StaffMemberId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasIndex(x => x.StaffMemberId)
                .IsUnique()
                .HasFilter("[StaffMemberId] IS NOT NULL");
        });

        ConfigureCommerce(modelBuilder);
    }
}
