using GrocerySaaS.Domain.Common;

namespace GrocerySaaS.Domain.Orders;

public static class CouponDiscountTypes
{
    public const string Percent = "Percent";
    public const string Fixed = "Fixed";
}

/// <summary>A promotion owned by one tenant store.</summary>
public sealed class OrderCoupon : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string DiscountType { get; set; } = CouponDiscountTypes.Percent;
    public decimal Value { get; set; }
    public DateTimeOffset StartsAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public int? UsageLimit { get; set; }
    public int UsageCount { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<OrderCouponRedemption> Redemptions { get; set; } = new List<OrderCouponRedemption>();
}
