using GrocerySaaS.Domain.Common;

namespace GrocerySaaS.Domain.Auditing;

/// <summary>Tenant-scoped, append-only event; stores changed field names but not previous/new field values.</summary>
public sealed class AuditLogEntry : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid? ActorUserId { get; set; }
    public string ActorName { get; set; } = "System";
    public string ActorRole { get; set; } = "System";
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public Guid? EntityId { get; set; }
    public string Summary { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
