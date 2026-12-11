namespace GrocerySaaS.Application.Payments;

public interface IPaymentService
{
    Task<CheckoutResult> PlaceOrderAsync(Guid customerId, Guid addressId, string paymentMethod,
        string? couponCode, string successUrl, string cancelUrl, CancellationToken ct = default);
    Task<string> RetryStripePaymentAsync(Guid customerId, Guid orderId, string successUrl,
        string cancelUrl, CancellationToken ct = default);
    Task<CouponQuote?> PreviewCouponAsync(Guid customerId, Guid addressId, string code,
        CancellationToken ct = default);
    Task<bool> HandleStripeWebhookAsync(byte[] payload, string signature, CancellationToken ct = default);
    Task<byte[]?> GetInvoicePdfAsync(Guid customerId, Guid orderId, CancellationToken ct = default);
}

public interface IOrderEmailService
{
    /// <summary>Sends the order email and attaches its PDF invoice. Failures are logged and do not roll back a paid/placed order.</summary>
    Task SendReceiptBestEffortAsync(Guid orderId, CancellationToken ct = default);
    Task SendStatusUpdateBestEffortAsync(Guid orderId, CancellationToken ct = default);
}
