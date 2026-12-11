using System.Data;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GrocerySaaS.Application.Payments;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Orders;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GrocerySaaS.Infrastructure.Payments;

/// <summary>Stripe Checkout integration; prices, tenant ownership, coupons, and callback signatures are server-verified.</summary>
public sealed class StripePaymentService(IDbContextFactory<GroceryDbContext> contextFactory,
    ITenantContext tenantContext, UserManager<User> userManager, IHttpClientFactory httpClientFactory,
    IOptions<StripeOptions> stripeOptions, InvoicePdfGenerator invoicePdfGenerator,
    IOrderEmailService orderEmailService, ILogger<StripePaymentService> logger) : IPaymentService
{
    private Guid TenantId => tenantContext.TenantId ?? throw new InvalidOperationException("A resolved store tenant is required.");

    public async Task<CouponQuote?> PreviewCouponAsync(Guid customerId, Guid addressId, string code,
        CancellationToken ct = default)
    {
        await EnsureCustomerAsync(customerId);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var address = await db.CustomerAddresses.Include(a => a.DeliveryArea)
            .SingleOrDefaultAsync(a => a.Id == addressId && a.CustomerId == customerId, ct)
            ?? throw new KeyNotFoundException("Choose a saved delivery address.");
        var cart = await db.CustomerCarts.Include(c => c.Items).SingleOrDefaultAsync(c => c.CustomerId == customerId, ct)
            ?? throw new InvalidOperationException("Your cart is empty.");
        var products = await db.Products.Where(p => cart.Items.Select(i => i.ProductId).Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);
        if (products.Count != cart.Items.Count) throw new InvalidOperationException("One or more cart items are no longer available.");
        var subtotal = cart.Items.Sum(i => (products[i.ProductId].DiscountPrice ?? products[i.ProductId].Price) * i.Quantity);
        var coupon = await FindValidCouponAsync(db, code, ct);
        var discount = CalculateDiscount(coupon, subtotal);
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == TenantId, ct);
        return new CouponQuote(coupon.Code, coupon.DiscountType, discount, subtotal,
            address.DeliveryArea.DeliveryFee, subtotal - discount + address.DeliveryArea.DeliveryFee, tenant.Currency);
    }

    public async Task<CheckoutResult> PlaceOrderAsync(Guid customerId, Guid addressId, string paymentMethod,
        string? couponCode, string successUrl, string cancelUrl, CancellationToken ct = default)
    {
        var customer = await EnsureCustomerAsync(customerId);
        if (paymentMethod is not (CheckoutPaymentMethods.CashOnDelivery or CheckoutPaymentMethods.Stripe))
            throw new InvalidOperationException("Choose Cash on Delivery or card payment.");
        if (paymentMethod == CheckoutPaymentMethods.Stripe) ValidateReturnUrls(successUrl, cancelUrl);

        Guid orderId;
        Guid paymentId;
        Guid cartId;
        Dictionary<Guid, int> cartSnapshot;
        string orderNumber;
        decimal total;
        string currency;
        await using (var db = await contextFactory.CreateDbContextAsync(ct))
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            var cart = await db.CustomerCarts.Include(c => c.Items).SingleOrDefaultAsync(c => c.CustomerId == customerId, ct)
                ?? throw new InvalidOperationException("Your cart is empty.");
            if (cart.Items.Count == 0) throw new InvalidOperationException("Your cart is empty.");
            var address = await db.CustomerAddresses.Include(a => a.DeliveryArea)
                .SingleOrDefaultAsync(a => a.Id == addressId && a.CustomerId == customerId, ct)
                ?? throw new KeyNotFoundException("Choose a saved delivery address.");
            if (!address.DeliveryArea.IsActive) throw new InvalidOperationException("This delivery area is no longer available.");
            var productIds = cart.Items.Select(i => i.ProductId).Distinct().ToArray();
            var products = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            if (products.Count != productIds.Length) throw new InvalidOperationException("One or more cart items are no longer available.");
            foreach (var item in cart.Items)
            {
                var product = products[item.ProductId];
                if (product.StockQuantity < item.Quantity)
                    throw new InvalidOperationException($"Only {product.StockQuantity} {product.Unit} of {product.Name} are available. Update your cart and try again.");
            }
            var subtotal = cart.Items.Sum(i => (products[i.ProductId].DiscountPrice ?? products[i.ProductId].Price) * i.Quantity);
            if (subtotal < address.DeliveryArea.MinimumOrderAmount)
                throw new InvalidOperationException($"The minimum order for {address.DeliveryArea.Name} is {address.DeliveryArea.MinimumOrderAmount:0.00}.");
            OrderCoupon? coupon = null;
            var discount = 0m;
            if (!string.IsNullOrWhiteSpace(couponCode))
            {
                coupon = await FindValidCouponAsync(db, couponCode, ct);
                discount = CalculateDiscount(coupon, subtotal);
                coupon.UsageCount++;
                coupon.UpdatedAtUtc = DateTimeOffset.UtcNow;
            }
            var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == TenantId, ct)
                ?? throw new InvalidOperationException("Store configuration is missing.");
            currency = tenant.Currency.ToUpperInvariant();
            orderId = Guid.NewGuid();
            paymentId = Guid.NewGuid();
            orderNumber = $"MP-{DateTimeOffset.UtcNow:yyMMdd}-{Guid.NewGuid():N}"[..20].ToUpperInvariant();
            total = subtotal - discount + address.DeliveryArea.DeliveryFee;
            var order = new CustomerOrder
            {
                Id = orderId, CustomerId = customerId, DeliveryAreaId = address.DeliveryAreaId,
                OrderNumber = orderNumber, Status = CustomerOrderStatuses.Pending,
                PaymentMethod = paymentMethod, PaymentStatus = PaymentStatuses.Pending,
                CouponId = coupon?.Id, CouponCode = coupon?.Code, DiscountAmount = discount,
                ItemCount = cart.Items.Sum(i => i.Quantity), Subtotal = subtotal,
                DeliveryFee = address.DeliveryArea.DeliveryFee, Total = total,
                RecipientName = address.RecipientName, PhoneNumber = address.PhoneNumber,
                AddressLine1 = address.AddressLine1, AddressLine2 = address.AddressLine2,
                City = address.City, Region = address.Region, PostalCode = address.PostalCode,
                Country = address.Country, DeliveryAreaName = address.DeliveryArea.Name
            };
            foreach (var item in cart.Items)
            {
                var product = products[item.ProductId];
                var price = product.DiscountPrice ?? product.Price;
                order.Items.Add(new CustomerOrderItem
                {
                    ProductId = product.Id, ProductName = product.Name, Unit = product.Unit,
                    UnitPrice = price, Quantity = item.Quantity, LineTotal = price * item.Quantity
                });
            }
            order.StatusHistory.Add(new CustomerOrderStatusHistory
            {
                EventType = "StatusChanged", Status = order.Status, ActorRole = RoleNames.Customer,
                ActorUserId = customerId, ActorName = customer.DisplayName,
                Note = paymentMethod == CheckoutPaymentMethods.Stripe ? "Order placed; awaiting card payment." : "Order placed; awaiting store confirmation."
            });
            order.Payments.Add(new PaymentRecord
            {
                Id = paymentId, Provider = paymentMethod == CheckoutPaymentMethods.Stripe ? "Stripe" : "CashOnDelivery",
                Status = PaymentStatuses.Pending, Amount = total, Currency = currency
            });
            db.CustomerOrders.Add(order);
            if (coupon is not null)
                db.OrderCouponRedemptions.Add(new OrderCouponRedemption
                {
                    TenantId = TenantId, CouponId = coupon.Id, OrderId = orderId, CustomerId = customerId,
                    DiscountAmount = discount, Status = "Used"
                });
            cartId = cart.Id;
            cartSnapshot = cart.Items.ToDictionary(i => i.ProductId, i => i.Quantity);
            if (paymentMethod == CheckoutPaymentMethods.CashOnDelivery) db.CustomerCarts.Remove(cart);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        if (paymentMethod == CheckoutPaymentMethods.CashOnDelivery)
        {
            await orderEmailService.SendReceiptBestEffortAsync(orderId, ct);
            return new CheckoutResult(orderId, orderNumber, paymentMethod, total, currency, null);
        }

        try
        {
            var url = await CreateStripeSessionAsync(orderId, paymentId, orderNumber, customer.Email ?? "",
                total, currency, successUrl.Replace("__ORDER_ID__", orderId.ToString(), StringComparison.Ordinal),
                cancelUrl.Replace("__ORDER_ID__", orderId.ToString(), StringComparison.Ordinal), ct);
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var payment = await db.PaymentRecords.SingleAsync(p => p.Id == paymentId, ct);
            payment.ProviderReference = url.SessionId;
            payment.UpdatedAtUtc = DateTimeOffset.UtcNow;
            var cart = await db.CustomerCarts.Include(c => c.Items).SingleOrDefaultAsync(c => c.Id == cartId, ct);
            if (cart is not null && cart.Items.Count == cartSnapshot.Count &&
                cart.Items.All(i => cartSnapshot.TryGetValue(i.ProductId, out var q) && q == i.Quantity))
                db.CustomerCarts.Remove(cart);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new CheckoutResult(orderId, orderNumber, paymentMethod, total, currency, url.Url);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await ReleaseFailedCheckoutAsync(orderId, paymentId, ex.Message, ct);
            logger.LogWarning(ex, "Stripe Checkout session could not be created for order {OrderNumber}", orderNumber);
            throw new InvalidOperationException("Card checkout could not be started. Your bag is still available; please try again.");
        }
    }

    public async Task<string> RetryStripePaymentAsync(Guid customerId, Guid orderId, string successUrl,
        string cancelUrl, CancellationToken ct = default)
    {
        var customer = await EnsureCustomerAsync(customerId);
        ValidateReturnUrls(successUrl, cancelUrl);
        Guid paymentId;
        string orderNumber, currency;
        decimal total;
        await using (var db = await contextFactory.CreateDbContextAsync(ct))
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            var order = await db.CustomerOrders.SingleOrDefaultAsync(o => o.Id == orderId && o.CustomerId == customerId, ct)
                ?? throw new KeyNotFoundException("Order was not found for this customer.");
            if (order.PaymentStatus == "Paid" || order.Status is CustomerOrderStatuses.Cancelled or CustomerOrderStatuses.Delivered)
                throw new InvalidOperationException("This order cannot be paid again.");
            if (order.PaymentMethod != CheckoutPaymentMethods.Stripe)
                throw new InvalidOperationException("This order was not created for card payment.");
            var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == TenantId, ct);
            paymentId = Guid.NewGuid(); orderNumber = order.OrderNumber; total = order.Total; currency = tenant.Currency.ToUpperInvariant();
            order.PaymentStatus = PaymentStatuses.Pending;
            order.Payments.Add(new PaymentRecord { Id = paymentId, Provider = "Stripe", Amount = total, Currency = currency });
            order.StatusHistory.Add(new CustomerOrderStatusHistory
            {
                TenantId = TenantId, EventType = "PaymentRetry", Status = order.Status, ActorRole = RoleNames.Customer,
                ActorUserId = customerId, ActorName = customer.DisplayName, Note = "Customer retried card payment."
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        try
        {
            var session = await CreateStripeSessionAsync(orderId, paymentId, orderNumber, customer.Email ?? "", total, currency,
                successUrl.Replace("__ORDER_ID__", orderId.ToString(), StringComparison.Ordinal),
                cancelUrl.Replace("__ORDER_ID__", orderId.ToString(), StringComparison.Ordinal), ct);
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            var payment = await db.PaymentRecords.SingleAsync(p => p.Id == paymentId, ct);
            payment.ProviderReference = session.SessionId;
            payment.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return session.Url;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await MarkRetryFailedAsync(orderId, paymentId, ex.Message, ct);
            logger.LogWarning(ex, "Stripe payment retry could not be started for order {OrderId}", orderId);
            throw new InvalidOperationException("Card payment retry could not be started. Please try again.");
        }
    }

    public async Task<bool> HandleStripeWebhookAsync(byte[] payload, string signature, CancellationToken ct = default)
    {
        VerifyStripeSignature(payload, signature);
        using var json = JsonDocument.Parse(payload);
        var root = json.RootElement;
        var eventId = root.GetProperty("id").GetString() ?? throw new InvalidOperationException("Stripe event ID is missing.");
        var eventType = root.GetProperty("type").GetString() ?? "";
        var stripeObject = root.GetProperty("data").GetProperty("object");
        if (!eventType.StartsWith("checkout.session.", StringComparison.Ordinal)) return true;
        var sessionId = stripeObject.TryGetProperty("id", out var idElement) ? idElement.GetString() : null;
        var metadata = stripeObject.TryGetProperty("metadata", out var metadataElement) ? metadataElement : default;
        var orderId = ReadMetadataGuid(metadata, "order_id");
        var paymentId = ReadMetadataGuid(metadata, "payment_record_id");
        var eventTenantId = ReadMetadataGuid(metadata, "tenant_id");
        var requestTenantId = tenantContext.TenantId;
        if (eventTenantId == Guid.Empty || orderId == Guid.Empty || paymentId == Guid.Empty || string.IsNullOrWhiteSpace(sessionId) ||
            (requestTenantId.HasValue && requestTenantId.Value != eventTenantId))
            throw new UnauthorizedAccessException("Stripe event metadata does not match this store.");
        await using (var tenantDb = await contextFactory.CreateDbContextAsync(ct))
        {
            var resolvedTenant = await tenantDb.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == eventTenantId && t.IsActive, ct);
            if (resolvedTenant is null) throw new UnauthorizedAccessException("Stripe event belongs to an inactive or unknown store.");
            tenantContext.TenantId = resolvedTenant.Id;
            tenantContext.Subdomain = resolvedTenant.Subdomain;
        }
        var paid = stripeObject.TryGetProperty("payment_status", out var paymentStatus) && paymentStatus.GetString() == "paid";
        var paymentIntent = stripeObject.TryGetProperty("payment_intent", out var pi) && pi.ValueKind == JsonValueKind.String ? pi.GetString() : null;
        var shouldEmail = false;
        await using (var db = await contextFactory.CreateDbContextAsync(ct))
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
        {
            if (await db.PaymentWebhookEvents.AnyAsync(e => e.Provider == "Stripe" && e.ProviderEventId == eventId, ct)) return true;
            var payment = await db.PaymentRecords.Include(p => p.Order)
                .SingleOrDefaultAsync(p => p.Id == paymentId && p.OrderId == orderId, ct)
                ?? throw new KeyNotFoundException("Payment attempt was not found in this store.");
            if (payment.Provider != "Stripe" || payment.ProviderReference != sessionId)
                throw new UnauthorizedAccessException("Stripe session does not match this payment attempt.");
            if (stripeObject.TryGetProperty("amount_total", out var amountElement) && amountElement.TryGetInt64(out var amountMinor) &&
                stripeObject.TryGetProperty("currency", out var currencyElement) &&
                (amountMinor != ToMinorUnits(payment.Amount, payment.Currency) ||
                 !string.Equals(currencyElement.GetString(), payment.Currency, StringComparison.OrdinalIgnoreCase)))
                throw new UnauthorizedAccessException("Stripe session amount or currency does not match the order.");
            db.PaymentWebhookEvents.Add(new PaymentWebhookEvent
            {
                TenantId = TenantId, PaymentRecordId = payment.Id, Provider = "Stripe",
                ProviderEventId = eventId, EventType = eventType
            });
            var order = payment.Order;
            var now = DateTimeOffset.UtcNow;
            if ((eventType is "checkout.session.completed" or "checkout.session.async_payment_succeeded") && paid && payment.Status != PaymentStatuses.Succeeded)
            {
                payment.Status = PaymentStatuses.Succeeded;
                payment.PaymentIntentId = paymentIntent;
                payment.FailureReason = null;
                order.PaymentStatus = "Paid";
                shouldEmail = true;
                db.CustomerOrderStatusHistory.Add(new CustomerOrderStatusHistory
                {
                    TenantId = TenantId, OrderId = order.Id, EventType = "PaymentSucceeded", Status = order.Status,
                    ActorRole = "System", ActorName = "Stripe", Note = "Card payment was confirmed by Stripe."
                });
            }
            else if ((eventType is "checkout.session.expired" or "checkout.session.async_payment_failed") && payment.Status != PaymentStatuses.Succeeded)
            {
                payment.Status = eventType == "checkout.session.expired" ? PaymentStatuses.Expired : PaymentStatuses.Failed;
                payment.FailureReason = eventType == "checkout.session.expired" ? "Checkout session expired." : "Stripe reported that payment failed.";
                order.PaymentStatus = payment.Status;
                db.CustomerOrderStatusHistory.Add(new CustomerOrderStatusHistory
                {
                    TenantId = TenantId, OrderId = order.Id, EventType = "PaymentFailed", Status = order.Status,
                    ActorRole = "System", ActorName = "Stripe", Note = payment.FailureReason
                });
            }
            payment.UpdatedAtUtc = now;
            order.UpdatedAtUtc = now;
            order.ConcurrencyStamp = Guid.NewGuid().ToString("N");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        if (shouldEmail) await orderEmailService.SendReceiptBestEffortAsync(orderId, ct);
        return true;
    }

    public async Task<byte[]?> GetInvoicePdfAsync(Guid customerId, Guid orderId, CancellationToken ct = default)
    {
        await EnsureCustomerAsync(customerId);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var order = await db.CustomerOrders.AsNoTracking().Include(o => o.Customer).Include(o => o.Items)
            .SingleOrDefaultAsync(o => o.Id == orderId && o.CustomerId == customerId, ct);
        return order is null ? null : await BuildInvoicePdfAsync(db, order, ct);
    }

    private async Task<byte[]> BuildInvoicePdfAsync(GroceryDbContext db, CustomerOrder order, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == TenantId, ct);
        return invoicePdfGenerator.Generate(new InvoiceDocument(tenant.Name, tenant.ContactEmail ?? "", tenant.ContactPhone ?? "",
            tenant.Currency, order.OrderNumber, order.CreatedAtUtc, order.PaymentMethod, order.PaymentStatus,
            order.Customer.DisplayName, order.Customer.Email ?? "", order.RecipientName, order.PhoneNumber,
            order.AddressLine1, order.AddressLine2, order.City, order.Region, order.PostalCode,
            order.Country, order.DeliveryAreaName, order.Items.OrderBy(i => i.ProductName)
                .Select(i => new InvoiceLine(i.ProductName, i.Unit, i.Quantity, i.UnitPrice, i.LineTotal)).ToArray(),
            order.Subtotal, order.DiscountAmount, order.CouponCode, order.DeliveryFee, order.Total));
    }

    private async Task<User> EnsureCustomerAsync(Guid customerId)
    {
        var user = await userManager.FindByIdAsync(customerId.ToString());
        if (user is null || user.TenantId != TenantId || user.IsDeleted || !user.IsActive ||
            !await userManager.IsInRoleAsync(user, RoleNames.Customer))
            throw new UnauthorizedAccessException("A signed-in customer account for this store is required.");
        return user;
    }

    private async Task<OrderCoupon> FindValidCouponAsync(GroceryDbContext db, string rawCode, CancellationToken ct)
    {
        var code = rawCode.Trim().ToUpperInvariant();
        var coupon = await db.OrderCoupons.SingleOrDefaultAsync(c => c.Code == code, ct);
        var now = DateTimeOffset.UtcNow;
        if (coupon is null || !coupon.IsActive || now < coupon.StartsAtUtc || now > coupon.ExpiresAtUtc)
            throw new InvalidOperationException("That coupon is invalid or not currently active.");
        if (coupon.UsageLimit is int limit && coupon.UsageCount >= limit)
            throw new InvalidOperationException("That coupon has reached its usage limit.");
        return coupon;
    }

    private static decimal CalculateDiscount(OrderCoupon coupon, decimal subtotal)
    {
        var raw = coupon.DiscountType == CouponDiscountTypes.Percent
            ? subtotal * coupon.Value / 100m : coupon.Value;
        return Math.Min(subtotal, decimal.Round(raw, 2, MidpointRounding.AwayFromZero));
    }

    private async Task<(string SessionId, string Url)> CreateStripeSessionAsync(Guid orderId, Guid paymentId,
        string orderNumber, string email, decimal amount, string currency, string successUrl, string cancelUrl, CancellationToken ct)
    {
        var secret = stripeOptions.Value.SecretKey;
        if (string.IsNullOrWhiteSpace(secret)) throw new InvalidOperationException("Stripe secret key is not configured.");
        var form = new Dictionary<string, string>
        {
            ["mode"] = "payment", ["success_url"] = successUrl, ["cancel_url"] = cancelUrl,
            ["customer_email"] = email, ["client_reference_id"] = orderId.ToString(),
            ["line_items[0][price_data][currency]"] = currency.ToLowerInvariant(),
            ["line_items[0][price_data][unit_amount]"] = ToMinorUnits(amount, currency).ToString(CultureInfo.InvariantCulture),
            ["line_items[0][price_data][product_data][name]"] = $"Market order {orderNumber}",
            ["line_items[0][quantity]"] = "1",
            ["metadata[tenant_id]"] = TenantId.ToString(), ["metadata[order_id]"] = orderId.ToString(),
            ["metadata[payment_record_id]"] = paymentId.ToString(),
            ["payment_intent_data[metadata][tenant_id]"] = TenantId.ToString(),
            ["payment_intent_data[metadata][order_id]"] = orderId.ToString(),
            ["payment_intent_data[metadata][payment_record_id]"] = paymentId.ToString()
        };
        var client = httpClientFactory.CreateClient("Stripe");
        using var request = new HttpRequestMessage(HttpMethod.Post, "v1/checkout/sessions")
        {
            Content = new FormUrlEncodedContent(form)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var stripeResponse = await response.Content.ReadAsStringAsync(ct);
            logger.LogWarning("Stripe Checkout returned {StatusCode}: {Response}", (int)response.StatusCode,
                stripeResponse.Length > 700 ? stripeResponse[..700] : stripeResponse);
            throw new InvalidOperationException("Stripe declined to create the checkout session.");
        }
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var sessionId = result.RootElement.GetProperty("id").GetString();
        var url = result.RootElement.GetProperty("url").GetString();
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(url))
            throw new InvalidOperationException("Stripe returned an incomplete checkout session.");
        return (sessionId, url);
    }

    private void VerifyStripeSignature(byte[] payload, string signatureHeader)
    {
        var secret = stripeOptions.Value.WebhookSecret;
        if (string.IsNullOrWhiteSpace(secret)) throw new InvalidOperationException("Stripe webhook signing secret is not configured.");
        long timestamp = 0;
        var signatures = new List<string>();
        foreach (var part in signatureHeader.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var split = part.Split('=', 2);
            if (split.Length != 2) continue;
            if (split[0] == "t") long.TryParse(split[1], NumberStyles.None, CultureInfo.InvariantCulture, out timestamp);
            if (split[0] == "v1") signatures.Add(split[1]);
        }
        var tolerance = Math.Clamp(stripeOptions.Value.WebhookToleranceSeconds, 30, 900);
        if (timestamp <= 0 || Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - timestamp) > tolerance || signatures.Count == 0)
            throw new UnauthorizedAccessException("Stripe webhook signature is missing or expired.");
        var signedPayload = Encoding.UTF8.GetBytes(timestamp.ToString(CultureInfo.InvariantCulture) + "." + Encoding.UTF8.GetString(payload));
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), signedPayload);
        var valid = signatures.Any(value =>
        {
            try { return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(value), expected); }
            catch (FormatException) { return false; }
        });
        if (!valid) throw new UnauthorizedAccessException("Stripe webhook signature is invalid.");
    }

    private async Task MarkRetryFailedAsync(Guid orderId, Guid paymentId, string reason, CancellationToken ct)
    {
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            var payment = await db.PaymentRecords.SingleOrDefaultAsync(p => p.Id == paymentId, ct);
            var order = await db.CustomerOrders.Include(o => o.StatusHistory).SingleOrDefaultAsync(o => o.Id == orderId, ct);
            if (payment is not null && payment.Status != PaymentStatuses.Succeeded)
            {
                payment.Status = PaymentStatuses.Failed;
                payment.FailureReason = reason.Length > 500 ? reason[..500] : reason;
                payment.UpdatedAtUtc = DateTimeOffset.UtcNow;
            }
            if (order is not null && order.PaymentStatus != "Paid")
            {
                order.PaymentStatus = PaymentStatuses.Failed;
                order.UpdatedAtUtc = DateTimeOffset.UtcNow;
                order.ConcurrencyStamp = Guid.NewGuid().ToString("N");
                db.CustomerOrderStatusHistory.Add(new CustomerOrderStatusHistory
                {
                    TenantId = TenantId, OrderId = order.Id, EventType = "PaymentFailed", Status = order.Status,
                    ActorRole = "System", ActorName = "Checkout", Note = "Stripe payment retry could not be started."
                });
            }
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) { logger.LogError(ex, "Unable to record failed Stripe payment retry for order {OrderId}", orderId); }
    }

    private async Task ReleaseFailedCheckoutAsync(Guid orderId, Guid paymentId, string reason, CancellationToken ct)
    {
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var payment = await db.PaymentRecords.SingleOrDefaultAsync(p => p.Id == paymentId, ct);
            var order = await db.CustomerOrders.Include(o => o.StatusHistory).SingleOrDefaultAsync(o => o.Id == orderId, ct);
            if (payment is not null) { payment.Status = PaymentStatuses.Failed; payment.FailureReason = reason.Length > 500 ? reason[..500] : reason; payment.UpdatedAtUtc = DateTimeOffset.UtcNow; }
            if (order is not null)
            {
                order.PaymentStatus = PaymentStatuses.Failed;
                order.Status = CustomerOrderStatuses.Cancelled;
                order.UpdatedAtUtc = DateTimeOffset.UtcNow;
                order.ConcurrencyStamp = Guid.NewGuid().ToString("N");
                db.CustomerOrderStatusHistory.Add(new CustomerOrderStatusHistory
                {
                    TenantId = TenantId, OrderId = order.Id, EventType = "PaymentFailed", Status = order.Status,
                    ActorRole = "System", ActorName = "Checkout", Note = "Stripe checkout could not be started; coupon usage was released."
                });
                var redemption = await db.OrderCouponRedemptions.SingleOrDefaultAsync(r => r.OrderId == orderId && r.Status == "Used", ct);
                if (redemption is not null)
                {
                    redemption.Status = "Released";
                    var coupon = await db.OrderCoupons.SingleOrDefaultAsync(c => c.Id == redemption.CouponId, ct);
                    if (coupon is not null && coupon.UsageCount > 0) coupon.UsageCount--;
                }
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex) { logger.LogError(ex, "Unable to mark failed Stripe checkout for order {OrderId}", orderId); }
    }

    private static Guid ReadMetadataGuid(JsonElement metadata, string key) =>
        metadata.ValueKind == JsonValueKind.Object && metadata.TryGetProperty(key, out var value) && Guid.TryParse(value.GetString(), out var id) ? id : Guid.Empty;

    private static void ValidateReturnUrls(string successUrl, string cancelUrl)
    {
        if (!Uri.TryCreate(successUrl, UriKind.Absolute, out var success) || !Uri.TryCreate(cancelUrl, UriKind.Absolute, out var cancel) ||
            success.Scheme is not ("https" or "http") || cancel.Scheme is not ("https" or "http") || success.Authority != cancel.Authority)
            throw new InvalidOperationException("Payment return URLs must be absolute and use the same store origin.");
    }

    private static long ToMinorUnits(decimal amount, string currency)
    {
        var exponent = currency.ToUpperInvariant() switch
        {
            "BIF" or "CLP" or "DJF" or "GNF" or "ISK" or "JPY" or "KMF" or "KRW" or "MGA" or "PYG" or "RWF" or "UGX" or "VND" or "VUV" or "XAF" or "XOF" or "XPF" => 0,
            "BHD" or "JOD" or "KWD" or "OMR" or "TND" => 3,
            _ => 2
        };
        return decimal.ToInt64(decimal.Round(amount * (decimal)Math.Pow(10, exponent), 0, MidpointRounding.AwayFromZero));
    }
}
