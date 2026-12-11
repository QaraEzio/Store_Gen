using GrocerySaaS.Domain.Common;

namespace GrocerySaaS.Domain.Orders;

/// <summary>Append-only tenant-scoped status and assignment timeline for customer orders.</summary>
public sealed class CustomerOrderStatusHistory : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid OrderId { get; set; }
    public CustomerOrder Order { get; set; } = null!;
    public string EventType { get; set; } = "StatusChanged";
    public string Status { get; set; } = string.Empty;
    public string ActorRole { get; set; } = string.Empty;
    public Guid? ActorUserId { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string? Note { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
