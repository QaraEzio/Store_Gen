using GrocerySaaS.Domain.Common;

namespace GrocerySaaS.Domain.Orders;

/// <summary>Idempotency ledger for signed provider webhook events.</summary>
public sealed class PaymentWebhookEvent : ITenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid PaymentRecordId { get; set; }
    public PaymentRecord PaymentRecord { get; set; } = null!;
    public string Provider { get; set; } = "Stripe";
    public string ProviderEventId { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public DateTimeOffset ReceivedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
