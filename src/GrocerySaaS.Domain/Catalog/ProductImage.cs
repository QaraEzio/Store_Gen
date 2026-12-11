using GrocerySaaS.Domain.Common;
using GrocerySaaS.Domain.Products;

namespace GrocerySaaS.Domain.Catalog;

/// <summary>One safe, tenant-owned product image path and display position.</summary>
public sealed class ProductImage : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public string ImagePath { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsPrimary { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
