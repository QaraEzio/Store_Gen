using GrocerySaaS.Domain.Common;
using GrocerySaaS.Domain.Delivery;
using GrocerySaaS.Domain.Users;

namespace GrocerySaaS.Domain.Orders;

/// <summary>Minimal tenant-owned order summary retained for ShopAdmin customer history.</summary>
public sealed class CustomerOrder : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; set; }
    public User Customer { get; set; } = null!;
    public Guid? DeliveryAreaId { get; set; }
    public DeliveryArea? DeliveryArea { get; set; }
    public Guid? DeliveryManId { get; set; }
    public User? DeliveryMan { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending";
    public int ItemCount { get; set; }
    public decimal Subtotal { get; set; }
    public decimal DeliveryFee { get; set; }
    public decimal Total { get; set; }
    public string PaymentMethod { get; set; } = "CashOnDelivery";
    public string PaymentStatus { get; set; } = PaymentStatuses.Pending;
    public Guid? CouponId { get; set; }
    public OrderCoupon? Coupon { get; set; }
    public string? CouponCode { get; set; }
    public decimal DiscountAmount { get; set; }
    public ICollection<PaymentRecord> Payments { get; set; } = new List<PaymentRecord>();
    public string RecipientName { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string AddressLine1 { get; set; } = string.Empty;
    public string? AddressLine2 { get; set; }
    public string City { get; set; } = string.Empty;
    public string? Region { get; set; }
    public string? PostalCode { get; set; }
    public string Country { get; set; } = string.Empty;
    public string DeliveryAreaName { get; set; } = string.Empty;
    public string? FailureReason { get; set; }
    public bool InventoryCommitted { get; set; }
    public bool InventoryRestored { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string ConcurrencyStamp { get; set; } = Guid.NewGuid().ToString("N");
    public ICollection<CustomerOrderStatusHistory> StatusHistory { get; set; } = new List<CustomerOrderStatusHistory>();
    public ICollection<CustomerOrderItem> Items { get; set; } = new List<CustomerOrderItem>();
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
