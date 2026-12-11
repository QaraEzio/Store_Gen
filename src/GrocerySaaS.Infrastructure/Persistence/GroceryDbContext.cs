using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Common;
using GrocerySaaS.Domain.Auditing;
using GrocerySaaS.Domain.Delivery;
using GrocerySaaS.Domain.Orders;
using GrocerySaaS.Domain.Catalog;
using GrocerySaaS.Domain.Inventory;
using GrocerySaaS.Domain.Invitations;
using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Domain.Products;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Domain.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.Infrastructure.Persistence;

public sealed class GroceryDbContext(
    DbContextOptions<GroceryDbContext> options,
    ITenantContext tenantContext)
    : IdentityDbContext<User, IdentityRole<Guid>, Guid>(options)
{
    private readonly ITenantContext _tenantContext = tenantContext;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<InventoryMovement> InventoryMovements => Set<InventoryMovement>();
    public DbSet<DeliveryArea> DeliveryAreas => Set<DeliveryArea>();
    public DbSet<CustomerOrder> CustomerOrders => Set<CustomerOrder>();
    public DbSet<CustomerOrderItem> CustomerOrderItems => Set<CustomerOrderItem>();
    public DbSet<CustomerOrderStatusHistory> CustomerOrderStatusHistory => Set<CustomerOrderStatusHistory>();
    public DbSet<OrderCoupon> OrderCoupons => Set<OrderCoupon>();
    public DbSet<OrderCouponRedemption> OrderCouponRedemptions => Set<OrderCouponRedemption>();
    public DbSet<PaymentRecord> PaymentRecords => Set<PaymentRecord>();
    public DbSet<PaymentWebhookEvent> PaymentWebhookEvents => Set<PaymentWebhookEvent>();
    public DbSet<CustomerAddress> CustomerAddresses => Set<CustomerAddress>();
    public DbSet<CustomerCart> CustomerCarts => Set<CustomerCart>();
    public DbSet<CustomerCartItem> CustomerCartItems => Set<CustomerCartItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(GroceryDbContext).Assembly);

        // These filters use the request-scoped context. Null tenant context only exposes
        // platform-level accounts; it exposes no store-owned records.
        modelBuilder.Entity<User>().HasQueryFilter(u => u.TenantId == _tenantContext.TenantId && !u.IsDeleted);
        modelBuilder.Entity<Product>()
            .HasQueryFilter(p => p.TenantId == _tenantContext.TenantId && !p.IsDeleted);
        modelBuilder.Entity<Category>()
            .HasQueryFilter(c => c.TenantId == _tenantContext.TenantId && !c.IsDeleted);
        modelBuilder.Entity<ProductImage>()
            .HasQueryFilter(i => i.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<InventoryMovement>()
            .HasQueryFilter(m => m.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<DeliveryArea>()
            .HasQueryFilter(a => a.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<CustomerOrder>()
            .HasQueryFilter(o => o.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<CustomerOrderItem>()
            .HasQueryFilter(i => i.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<CustomerOrderStatusHistory>()
            .HasQueryFilter(h => h.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<OrderCoupon>().HasQueryFilter(c => c.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<OrderCouponRedemption>().HasQueryFilter(r => r.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<PaymentRecord>().HasQueryFilter(p => p.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<PaymentWebhookEvent>().HasQueryFilter(e => e.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<CustomerAddress>()
            .HasQueryFilter(a => a.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<CustomerCart>()
            .HasQueryFilter(c => c.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<CustomerCartItem>()
            .HasQueryFilter(i => i.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<Category>(entity =>
        {
            entity.ToTable("categories");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Name).HasMaxLength(120).IsRequired();
            entity.Property(c => c.Description).HasMaxLength(500);
            entity.Property(c => c.ImagePath).HasMaxLength(500);
            entity.HasAlternateKey(c => new { c.TenantId, c.Id }).HasName("AK_categories_TenantId_Id");
            entity.HasIndex(c => new { c.TenantId, c.ParentCategoryId, c.SortOrder });
            entity.HasIndex(c => new { c.TenantId, c.Name, c.ParentCategoryId }).IsUnique();
            entity.HasOne(c => c.ParentCategory).WithMany()
                .HasForeignKey(c => new { c.TenantId, c.ParentCategoryId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Product>(entity =>
        {
            entity.Property(p => p.Description).HasMaxLength(4000).IsRequired();
            entity.Property(p => p.Sku).HasMaxLength(80).IsRequired();
            entity.Property(p => p.Unit).HasMaxLength(32).IsRequired();
            entity.Property(p => p.Price).HasPrecision(12, 2);
            entity.Property(p => p.DiscountPrice).HasPrecision(12, 2);
            entity.HasIndex(p => new { p.TenantId, p.Sku }).IsUnique();
            entity.HasIndex(p => new { p.TenantId, p.CategoryId });
            entity.HasOne(p => p.Category).WithMany()
                .HasForeignKey(p => new { p.TenantId, p.CategoryId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ProductImage>(entity =>
        {
            entity.ToTable("product_images");
            entity.HasKey(i => i.Id);
            entity.Property(i => i.ImagePath).HasMaxLength(500).IsRequired();
            entity.HasIndex(i => new { i.TenantId, i.ProductId, i.SortOrder });
            entity.HasOne(i => i.Product).WithMany(p => p.Images)
                .HasForeignKey(i => new { i.TenantId, i.ProductId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<InventoryMovement>(entity =>
        {
            entity.ToTable("inventory_movements");
            entity.HasKey(m => m.Id);
            entity.Property(m => m.Type).HasConversion<string>().HasMaxLength(24);
            entity.Property(m => m.Note).HasMaxLength(500);
            entity.HasIndex(m => new { m.TenantId, m.ProductId, m.CreatedAtUtc });
            entity.HasOne(m => m.Product).WithMany(p => p.InventoryMovements)
                .HasForeignKey(m => new { m.TenantId, m.ProductId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<DeliveryArea>(entity =>
        {
            entity.ToTable("delivery_areas");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Name).HasMaxLength(120).IsRequired();
            entity.Property(a => a.Description).HasMaxLength(500);
            entity.Property(a => a.DeliveryFee).HasPrecision(12, 2);
            entity.Property(a => a.MinimumOrderAmount).HasPrecision(12, 2);
            entity.HasAlternateKey(a => new { a.TenantId, a.Id }).HasName("AK_delivery_areas_TenantId_Id");
            entity.HasIndex(a => new { a.TenantId, a.SortOrder, a.Name });
            entity.HasOne<Tenant>().WithMany().HasForeignKey(a => a.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<OrderCoupon>(entity =>
        {
            entity.ToTable("order_coupons");
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Code).HasMaxLength(32).IsRequired();
            entity.Property(c => c.DiscountType).HasMaxLength(16).IsRequired();
            entity.Property(c => c.Value).HasPrecision(12, 2);
            entity.HasAlternateKey(c => new { c.TenantId, c.Id }).HasName("AK_order_coupons_TenantId_Id");
            entity.HasIndex(c => new { c.TenantId, c.Code }).IsUnique();
            entity.HasOne<Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<CustomerOrder>(entity =>
        {
            entity.ToTable("customer_orders");
            entity.HasKey(o => o.Id);
            entity.Property(o => o.OrderNumber).HasMaxLength(48).IsRequired();
            entity.Property(o => o.Status).HasMaxLength(32).IsRequired();
            entity.Property(o => o.Subtotal).HasPrecision(12, 2);
            entity.Property(o => o.DeliveryFee).HasPrecision(12, 2);
            entity.Property(o => o.Total).HasPrecision(12, 2);
            entity.Property(o => o.PaymentMethod).HasMaxLength(32).IsRequired();
            entity.Property(o => o.PaymentStatus).HasMaxLength(24).IsRequired();
            entity.Property(o => o.CouponCode).HasMaxLength(32);
            entity.Property(o => o.DiscountAmount).HasPrecision(12, 2);
            entity.Property(o => o.RecipientName).HasMaxLength(160).IsRequired();
            entity.Property(o => o.PhoneNumber).HasMaxLength(40).IsRequired();
            entity.Property(o => o.AddressLine1).HasMaxLength(200).IsRequired();
            entity.Property(o => o.AddressLine2).HasMaxLength(200);
            entity.Property(o => o.City).HasMaxLength(100).IsRequired();
            entity.Property(o => o.Region).HasMaxLength(100);
            entity.Property(o => o.PostalCode).HasMaxLength(24);
            entity.Property(o => o.Country).HasMaxLength(100).IsRequired();
            entity.Property(o => o.DeliveryAreaName).HasMaxLength(120).IsRequired();
            entity.Property(o => o.FailureReason).HasMaxLength(500);
            entity.Property(o => o.ConcurrencyStamp).HasMaxLength(40).IsConcurrencyToken();
            entity.HasAlternateKey(o => new { o.TenantId, o.Id }).HasName("AK_customer_orders_TenantId_Id");
            entity.HasIndex(o => new { o.TenantId, o.Status, o.CreatedAtUtc });
            entity.HasIndex(o => new { o.TenantId, o.DeliveryManId, o.Status });
            entity.HasIndex(o => new { o.TenantId, o.OrderNumber }).IsUnique();
            entity.HasIndex(o => new { o.TenantId, o.CustomerId, o.CreatedAtUtc });
            entity.HasOne(o => o.Customer).WithMany().HasForeignKey(o => o.CustomerId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(o => o.DeliveryArea).WithMany()
                .HasForeignKey(o => new { o.TenantId, o.DeliveryAreaId })
                .HasPrincipalKey(a => new { a.TenantId, a.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(o => o.DeliveryMan).WithMany()
                .HasForeignKey(o => o.DeliveryManId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(o => o.Coupon).WithMany()
                .HasForeignKey(o => new { o.TenantId, o.CouponId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<CustomerOrderStatusHistory>(entity =>
        {
            entity.ToTable("customer_order_status_history");
            entity.HasKey(h => h.Id);
            entity.Property(h => h.EventType).HasMaxLength(32).IsRequired();
            entity.Property(h => h.Status).HasMaxLength(32).IsRequired();
            entity.Property(h => h.ActorRole).HasMaxLength(32).IsRequired();
            entity.Property(h => h.ActorName).HasMaxLength(160).IsRequired();
            entity.Property(h => h.Note).HasMaxLength(500);
            entity.HasIndex(h => new { h.TenantId, h.OrderId, h.CreatedAtUtc });
            entity.HasOne(h => h.Order).WithMany(o => o.StatusHistory)
                .HasForeignKey(h => new { h.TenantId, h.OrderId })
                .HasPrincipalKey(o => new { o.TenantId, o.Id }).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<OrderCouponRedemption>(entity =>
        {
            entity.ToTable("order_coupon_redemptions");
            entity.HasKey(r => r.Id);
            entity.Property(r => r.DiscountAmount).HasPrecision(12, 2);
            entity.Property(r => r.Status).HasMaxLength(16).IsRequired();
            entity.HasIndex(r => new { r.TenantId, r.OrderId }).IsUnique();
            entity.HasIndex(r => new { r.TenantId, r.CouponId, r.Status });
            entity.HasOne(r => r.Coupon).WithMany(c => c.Redemptions)
                .HasForeignKey(r => new { r.TenantId, r.CouponId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(r => r.Order).WithMany()
                .HasForeignKey(r => new { r.TenantId, r.OrderId })
                .HasPrincipalKey(o => new { o.TenantId, o.Id }).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<PaymentRecord>(entity =>
        {
            entity.ToTable("payment_records");
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Provider).HasMaxLength(24).IsRequired();
            entity.Property(p => p.Status).HasMaxLength(24).IsRequired();
            entity.Property(p => p.Amount).HasPrecision(12, 2);
            entity.Property(p => p.Currency).HasMaxLength(3).IsRequired();
            entity.Property(p => p.ProviderReference).HasMaxLength(160);
            entity.Property(p => p.PaymentIntentId).HasMaxLength(160);
            entity.Property(p => p.FailureReason).HasMaxLength(500);
            entity.HasAlternateKey(p => new { p.TenantId, p.Id }).HasName("AK_payment_records_TenantId_Id");
            entity.HasIndex(p => new { p.TenantId, p.OrderId, p.CreatedAtUtc });
            entity.HasIndex(p => new { p.TenantId, p.Provider, p.ProviderReference }).IsUnique();
            entity.HasOne(p => p.Order).WithMany(o => o.Payments)
                .HasForeignKey(p => new { p.TenantId, p.OrderId })
                .HasPrincipalKey(o => new { o.TenantId, o.Id }).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<PaymentWebhookEvent>(entity =>
        {
            entity.ToTable("payment_webhook_events");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Provider).HasMaxLength(24).IsRequired();
            entity.Property(e => e.ProviderEventId).HasMaxLength(160).IsRequired();
            entity.Property(e => e.EventType).HasMaxLength(100).IsRequired();
            entity.HasAlternateKey(e => new { e.TenantId, e.Id }).HasName("AK_payment_webhook_events_TenantId_Id");
            entity.HasIndex(e => new { e.Provider, e.ProviderEventId }).IsUnique();
            entity.HasOne(e => e.PaymentRecord).WithMany()
                .HasForeignKey(e => new { e.TenantId, e.PaymentRecordId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<CustomerOrderItem>(entity =>
        {
            entity.ToTable("customer_order_items");
            entity.HasKey(i => i.Id);
            entity.Property(i => i.ProductName).HasMaxLength(160).IsRequired();
            entity.Property(i => i.Unit).HasMaxLength(32).IsRequired();
            entity.Property(i => i.UnitPrice).HasPrecision(12, 2);
            entity.Property(i => i.LineTotal).HasPrecision(12, 2);
            entity.HasIndex(i => new { i.TenantId, i.OrderId });
            entity.HasOne(i => i.Order).WithMany(o => o.Items)
                .HasForeignKey(i => new { i.TenantId, i.OrderId })
                .HasPrincipalKey(o => new { o.TenantId, o.Id }).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<CustomerAddress>(entity =>
        {
            entity.ToTable("customer_addresses");
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Label).HasMaxLength(40).IsRequired();
            entity.Property(a => a.RecipientName).HasMaxLength(160).IsRequired();
            entity.Property(a => a.PhoneNumber).HasMaxLength(40).IsRequired();
            entity.Property(a => a.AddressLine1).HasMaxLength(200).IsRequired();
            entity.Property(a => a.AddressLine2).HasMaxLength(200);
            entity.Property(a => a.City).HasMaxLength(100).IsRequired();
            entity.Property(a => a.Region).HasMaxLength(100);
            entity.Property(a => a.PostalCode).HasMaxLength(24);
            entity.Property(a => a.Country).HasMaxLength(100).IsRequired();
            entity.HasIndex(a => new { a.TenantId, a.CustomerId });
            entity.HasOne<User>().WithMany().HasForeignKey(a => a.CustomerId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(a => a.DeliveryArea).WithMany()
                .HasForeignKey(a => new { a.TenantId, a.DeliveryAreaId })
                .HasPrincipalKey(d => new { d.TenantId, d.Id }).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<CustomerCart>(entity =>
        {
            entity.ToTable("customer_carts");
            entity.HasKey(c => c.Id);
            entity.HasAlternateKey(c => new { c.TenantId, c.Id }).HasName("AK_customer_carts_TenantId_Id");
            entity.HasIndex(c => new { c.TenantId, c.CustomerId }).IsUnique();
            entity.HasOne<User>().WithMany().HasForeignKey(c => c.CustomerId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<CustomerCartItem>(entity =>
        {
            entity.ToTable("customer_cart_items");
            entity.HasKey(i => i.Id);
            entity.HasIndex(i => new { i.TenantId, i.CartId, i.ProductId }).IsUnique();
            entity.HasOne(i => i.Cart).WithMany(c => c.Items)
                .HasForeignKey(i => new { i.TenantId, i.CartId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Product>().WithMany()
                .HasForeignKey(i => new { i.TenantId, i.ProductId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Invitation>()
            .HasQueryFilter(i => i.TenantId == _tenantContext.TenantId);
        modelBuilder.Entity<AuditLogEntry>(entity =>
        {
            entity.ToTable("audit_log_entries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ActorName).HasMaxLength(160).IsRequired();
            entity.Property(e => e.ActorRole).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Action).HasMaxLength(80).IsRequired();
            entity.Property(e => e.EntityType).HasMaxLength(120).IsRequired();
            entity.Property(e => e.Summary).HasMaxLength(500).IsRequired();
            entity.HasIndex(e => new { e.TenantId, e.CreatedAtUtc });
            entity.HasQueryFilter(e => e.TenantId == _tenantContext.TenantId);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyOwnershipAndSoftDeleteRules();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ApplyOwnershipAndSoftDeleteRules();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ApplyOwnershipAndSoftDeleteRules()
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var entry in ChangeTracker.Entries<ITenantEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                if (_tenantContext.TenantId is not Guid tenantId)
                    throw new InvalidOperationException("Cannot create tenant-owned data without a resolved tenant.");
                entry.Entity.TenantId = tenantId;
            }
            else if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                if (_tenantContext.TenantId is not Guid tenantId || entry.Entity.TenantId != tenantId)
                    throw new InvalidOperationException("A request cannot modify data owned by another tenant.");
                entry.Property(nameof(ITenantEntity.TenantId)).IsModified = false;
            }
        }

        foreach (var entry in ChangeTracker.Entries<User>())
        {
            var tenantProperty = entry.Property(u => u.TenantId);
            if (entry.State == EntityState.Added)
            {
                if (_tenantContext.TenantId is Guid currentTenant)
                {
                    if (entry.Entity.TenantId is not null && entry.Entity.TenantId != currentTenant)
                        throw new InvalidOperationException("A user cannot be created for another tenant.");
                    entry.Entity.TenantId = currentTenant;
                }
                else if (entry.Entity.TenantId is not null)
                {
                    throw new InvalidOperationException("A platform request cannot create a tenant-owned user.");
                }
                entry.Entity.CreatedAtUtc = now;
            }
            else if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                if (entry.Entity.TenantId != _tenantContext.TenantId ||
                    tenantProperty.OriginalValue != _tenantContext.TenantId)
                    throw new InvalidOperationException("A request cannot modify a user owned by another tenant.");
                tenantProperty.IsModified = false;
            }
        }

        foreach (var entry in ChangeTracker.Entries<ISoftDeletable>())
        {
            if (entry.State == EntityState.Deleted)
            {
                entry.State = EntityState.Modified;
                entry.Entity.IsDeleted = true;
                entry.Entity.DeletedAtUtc = now;
            }
        }

        foreach (var entry in ChangeTracker.Entries<Product>().Where(e => e.State == EntityState.Added))
        {
            entry.Entity.CreatedAtUtc = now;
            entry.Entity.UpdatedAtUtc = now;
        }

        // Append a value-free audit event for tenant-owned mutations; never serialize PII or field values.
        if (_tenantContext.TenantId is Guid auditTenant)
        {
            var changes = ChangeTracker.Entries<ITenantEntity>()
                .Where(e => e.Entity is not AuditLogEntry && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                .ToList();
            foreach (var change in changes)
            {
                var id = change.Property("Id").CurrentValue;
                AuditLogEntries.Add(new AuditLogEntry
                {
                    TenantId = auditTenant,
                    ActorUserId = _tenantContext.ActorUserId,
                    ActorName = _tenantContext.ActorName ?? "System",
                    ActorRole = _tenantContext.ActorRole ?? "System",
                    Action = change.State.ToString(),
                    EntityType = change.Metadata.ClrType.Name,
                    EntityId = id is Guid guid ? guid : null,
                    Summary = $"{change.Metadata.ClrType.Name} record {change.State.ToString().ToLowerInvariant()}"
                });
            }
        }
        foreach (var entry in ChangeTracker.Entries<Product>().Where(e => e.State == EntityState.Modified))
            entry.Entity.UpdatedAtUtc = now;
    }
}
