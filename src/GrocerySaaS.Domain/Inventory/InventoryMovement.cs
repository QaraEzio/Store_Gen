using GrocerySaaS.Domain.Common;

namespace GrocerySaaS.Domain.Inventory;

public enum InventoryMovementType { Opening, Restock, Sale, Adjustment, OrderCancellation }

/// <summary>Immutable audit row for a stock change. QuantityChange may be negative.</summary>
public sealed class InventoryMovement : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ProductId { get; set; }
    public Products.Product Product { get; set; } = null!;
    public InventoryMovementType Type { get; set; }
    public int QuantityBefore { get; set; }
    public int QuantityChange { get; set; }
    public int QuantityAfter { get; set; }
    public string? Note { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
