using GrocerySaaS.Domain.Common;

namespace GrocerySaaS.Domain.Orders;

/// <summary>Coupon usage bound to a tenant-owned customer order.</summary>
public sealed class OrderCouponRedemption : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CouponId { get; set; }
    public OrderCoupon Coupon { get; set; } = null!;
    public Guid OrderId { get; set; }
    public CustomerOrder Order { get; set; } = null!;
    public Guid CustomerId { get; set; }
    public decimal DiscountAmount { get; set; }
    public string Status { get; set; } = "Used";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
