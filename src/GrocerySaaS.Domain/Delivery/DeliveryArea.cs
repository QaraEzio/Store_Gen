using GrocerySaaS.Domain.Common;

namespace GrocerySaaS.Domain.Delivery;

/// <summary>A delivery zone and its store-specific pricing rules.</summary>
public sealed class DeliveryArea : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal DeliveryFee { get; set; }
    public decimal MinimumOrderAmount { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
