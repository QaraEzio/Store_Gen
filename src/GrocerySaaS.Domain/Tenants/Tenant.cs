namespace GrocerySaaS.Domain.Tenants;

/// <summary>A store directory entry. Tenant records are platform-wide, not tenant-scoped.</summary>
public sealed class Tenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Subdomain { get; set; } = string.Empty;
    public Guid PlanId { get; set; }
    public bool IsActive { get; set; } = true;
    public string? LogoPath { get; set; }
    public string PrimaryColor { get; set; } = "#166534";
    public string SecondaryColor { get; set; } = "#f59e0b";
    public string Currency { get; set; } = "USD";
    public string? ContactEmail { get; set; }
    public string? ContactPhone { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SuspendedAtUtc { get; set; }
}
