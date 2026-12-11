namespace GrocerySaaS.Application.Tenancy;

/// <summary>Request-scoped tenant identity, filled by tenant middleware.</summary>
public interface ITenantContext
{
    Guid? TenantId { get; set; }
    string? Subdomain { get; set; }
    Guid? ActorUserId { get; set; }
    string? ActorName { get; set; }
    string? ActorRole { get; set; }
}
