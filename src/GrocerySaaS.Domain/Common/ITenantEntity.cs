namespace GrocerySaaS.Domain.Common;

/// <summary>Implemented by every row owned by one shop.</summary>
public interface ITenantEntity
{
    Guid TenantId { get; set; }
}
