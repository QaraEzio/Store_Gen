using GrocerySaaS.Domain.Catalog;
using GrocerySaaS.Domain.Common;
using GrocerySaaS.Domain.Inventory;

namespace GrocerySaaS.Domain.Products;

/// <summary>Tenant-owned catalog item. Stock changes are recorded in InventoryMovements.</summary>
public sealed class Product : ITenantEntity, ISoftDeletable
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public decimal? DiscountPrice { get; set; }
    public string Unit { get; set; } = "each";
    public int StockQuantity { get; set; }
    public int LowStockThreshold { get; set; } = 5;
    public ICollection<ProductImage> Images { get; set; } = new List<ProductImage>();
    public ICollection<InventoryMovement> InventoryMovements { get; set; } = new List<InventoryMovement>();
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
}
