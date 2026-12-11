using GrocerySaaS.Domain.Common;

namespace GrocerySaaS.Domain.Orders;

public static class PaymentStatuses
{
    public const string Pending = "Pending";
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
    public const string Expired = "Expired";
}

/// <summary>Durable record for one payment attempt; provider secrets are never persisted here.</summary>
public sealed class PaymentRecord : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid OrderId { get; set; }
    public CustomerOrder Order { get; set; } = null!;
    public string Provider { get; set; } = "Stripe";
    public string Status { get; set; } = PaymentStatuses.Pending;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "USD";
    public string? ProviderReference { get; set; }
    public string? PaymentIntentId { get; set; }
    public string? FailureReason { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
