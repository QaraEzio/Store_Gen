using System.ComponentModel.DataAnnotations;

namespace GrocerySaaS.Application.Payments;

public static class CheckoutPaymentMethods
{
    public const string CashOnDelivery = "CashOnDelivery";
    public const string Stripe = "Stripe";
}

public sealed record CouponView(Guid Id, string Code, string DiscountType, decimal Value,
    DateTimeOffset StartsAtUtc, DateTimeOffset ExpiresAtUtc, int? UsageLimit, int UsageCount, bool IsActive);
public sealed class CouponDraft
{
    public Guid? Id { get; set; }
    [Required, StringLength(32, MinimumLength = 3)] public string Code { get; set; } = string.Empty;
    [Required, StringLength(16)] public string DiscountType { get; set; } = "Percent";
    [Range(typeof(decimal), "0.01", "1000000")] public decimal Value { get; set; }
    public DateTimeOffset StartsAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAtUtc { get; set; } = DateTimeOffset.UtcNow.AddMonths(1);
    [Range(1, 1000000)] public int? UsageLimit { get; set; }
    public bool IsActive { get; set; } = true;
}
public sealed record CouponQuote(string Code, string DiscountType, decimal DiscountAmount,
    decimal Subtotal, decimal DeliveryFee, decimal Total, string Currency);
public sealed record CheckoutResult(Guid OrderId, string OrderNumber, string PaymentMethod,
    decimal Total, string Currency, string? PaymentUrl);
public sealed record InvoiceLine(string ProductName, string Unit, int Quantity, decimal UnitPrice, decimal LineTotal);
public sealed record InvoiceDocument(string StoreName, string StoreEmail, string StorePhone, string Currency,
    string InvoiceNumber, DateTimeOffset InvoiceDateUtc, string PaymentMethod, string PaymentStatus,
    string CustomerName, string CustomerEmail, string RecipientName, string RecipientPhone,
    string AddressLine1, string? AddressLine2, string City, string? Region, string? PostalCode,
    string Country, string DeliveryAreaName, IReadOnlyList<InvoiceLine> Items,
    decimal Subtotal, decimal DiscountAmount, string? CouponCode, decimal DeliveryFee, decimal Total);
