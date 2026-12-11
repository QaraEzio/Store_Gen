using System.ComponentModel.DataAnnotations;

namespace GrocerySaaS.Application.Orders;

public sealed record OrderAdminRow(Guid Id, string OrderNumber, string CustomerName, string CustomerEmail,
    string Status, int ItemCount, decimal Total, string DeliveryAreaName, string? DeliveryManName,
    DateTimeOffset CreatedAtUtc);
public sealed record OrderLineDetail(string ProductName, string Unit, decimal UnitPrice, int Quantity, decimal LineTotal);
public sealed record OrderTimelineEntry(Guid Id, string EventType, string Status, string DisplayStatus,
    string ActorRole, string ActorName, string? Note, DateTimeOffset CreatedAtUtc);
public sealed record OrderDeliveryManOption(Guid Id, string DisplayName, string PhoneNumber);
public sealed record PaymentAttemptView(string Provider, string Status, decimal Amount, string Currency,
    string? ProviderReference, DateTimeOffset CreatedAtUtc);
public sealed record OrderAdminDetail(Guid Id, string OrderNumber, string Status, string PaymentMethod,
    string PaymentStatus, decimal DiscountAmount, string? CouponCode, IReadOnlyList<PaymentAttemptView> Payments,
    int ItemCount, decimal Subtotal, decimal DeliveryFee, decimal Total, DateTimeOffset CreatedAtUtc,
    string CustomerName, string CustomerEmail, string? CustomerPhone, string RecipientName, string PhoneNumber,
    string AddressLine1, string? AddressLine2, string City, string? Region, string? PostalCode,
    string Country, string DeliveryAreaName, Guid? DeliveryManId, string? DeliveryManName,
    string? DeliveryManPhone, string? FailureReason, IReadOnlyList<OrderLineDetail> Items,
    IReadOnlyList<OrderTimelineEntry> Timeline);
public sealed record DriverOrderRow(Guid Id, string OrderNumber, string Status, string CustomerName,
    string PhoneNumber, string AddressLine1, string? AddressLine2, string City, string? Region,
    string? PostalCode, string Country, string DeliveryAreaName, int ItemCount, decimal Total,
    DateTimeOffset CreatedAtUtc, string? FailureReason);
public sealed record DriverOrderDetail(DriverOrderRow Order, IReadOnlyList<OrderLineDetail> Items,
    IReadOnlyList<OrderTimelineEntry> Timeline);

public sealed class ChangeOrderStatusRequest
{
    [Required, StringLength(32)] public string Status { get; set; } = string.Empty;
    [StringLength(500)] public string? Note { get; set; }
}
public sealed class AssignDeliveryManRequest
{
    [Required] public Guid? DeliveryManId { get; set; }
    [StringLength(500)] public string? Note { get; set; }
}
public sealed class DriverOrderActionRequest
{
    [Required, StringLength(32)] public string Status { get; set; } = string.Empty;
    [StringLength(500, MinimumLength = 5)] public string? FailureReason { get; set; }
}
