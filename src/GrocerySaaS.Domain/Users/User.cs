using GrocerySaaS.Domain.Common;
using GrocerySaaS.Domain.Delivery;
using Microsoft.AspNetCore.Identity;

namespace GrocerySaaS.Domain.Users;

/// <summary>
/// Identity account. Null TenantId is reserved for platform-level accounts such as SuperAdmin;
/// shop accounts always have a TenantId.
/// </summary>
public sealed class User : IdentityUser<Guid>, ISoftDeletable
{
    public Guid? TenantId { get; set; }
    public Guid? DeliveryAreaId { get; set; }
    public DeliveryArea? DeliveryArea { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
}
