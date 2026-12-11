using GrocerySaaS.Application.Tenancy;

namespace GrocerySaaS.Infrastructure.Tenancy;

/// <summary>One instance per HTTP request; never register this as a singleton.</summary>
public sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; set; }
    public string? Subdomain { get; set; }
    public Guid? ActorUserId { get; set; }
    public string? ActorName { get; set; }
    public string? ActorRole { get; set; }
}
