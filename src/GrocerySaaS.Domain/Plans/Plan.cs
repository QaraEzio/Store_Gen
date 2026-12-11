namespace GrocerySaaS.Domain.Plans;

/// <summary>A platform subscription tier and the limits/features granted to a store.</summary>
public sealed class Plan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public int MaxProducts { get; set; }
    public int MaxDeliveryMen { get; set; }
    public decimal MonthlyPrice { get; set; }
    /// <summary>Serialized feature flags, for example {"coupons":true,"reports":false}.</summary>
    public string FeaturesJson { get; set; } = "{}";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
