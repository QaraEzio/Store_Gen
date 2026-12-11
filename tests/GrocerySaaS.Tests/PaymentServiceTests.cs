using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GrocerySaaS.Application.Payments;
using GrocerySaaS.Application.Storefront;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Delivery;
using GrocerySaaS.Domain.Orders;
using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Domain.Products;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Payments;
using GrocerySaaS.Infrastructure.Persistence;
using GrocerySaaS.Infrastructure.Storefront;
using GrocerySaaS.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace GrocerySaaS.Tests;

public sealed class PaymentServiceTests
{
    [Fact]
    public async Task Coupon_dates_limits_and_cod_checkout_create_payment_record_and_invoice()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var tenant = new TenantContext { TenantId = tenantId, Subdomain = "promo" };
        var services = CreateServices(connection, tenant, new FakeStripeHandler());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await db.Database.EnsureCreatedAsync();
        var plan = new Plan { Name = "Test", MaxProducts = 20 };
        db.Plans.Add(plan);
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "Promo Market", Subdomain = "promo", PlanId = plan.Id, Currency = "USD", ContactEmail = "hello@promo.test" });
        var area = new DeliveryArea { TenantId = tenantId, Name = "Central", DeliveryFee = 2m, MinimumOrderAmount = 10m };
        var product = new Product { TenantId = tenantId, Name = "Oranges", Description = "Sweet", Sku = "ORG-1", Price = 10m, Unit = "bag", StockQuantity = 6 };
        db.DeliveryAreas.Add(area); db.Products.Add(product); await db.SaveChangesAsync();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        Assert.True((await roleManager.CreateAsync(new IdentityRole<Guid>(RoleNames.Customer))).Succeeded);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var customer = new User { UserName = "buyer@promo.test", Email = "buyer@promo.test", DisplayName = "Pat Buyer", TenantId = tenantId };
        Assert.True((await users.CreateAsync(customer)).Succeeded);
        Assert.True((await users.AddToRoleAsync(customer, RoleNames.Customer)).Succeeded);

        var storefront = scope.ServiceProvider.GetRequiredService<CustomerStorefrontService>();
        var address = await storefront.SaveAddressAsync(customer.Id, new AddressDraft
        {
            Label = "Home", RecipientName = "Pat Buyer", PhoneNumber = "+1 555 123 4567",
            AddressLine1 = "10 Orange Street", City = "Los Angeles", Region = "CA", PostalCode = "90001",
            Country = "United States", DeliveryAreaId = area.Id, IsDefault = true
        });
        await storefront.AddToCartAsync(customer.Id, product.Id, 3);
        var couponService = scope.ServiceProvider.GetRequiredService<ICouponManagementService>();
        var coupon = await couponService.SaveCouponAsync(new CouponDraft
        {
            Code = "spring10", DiscountType = CouponDiscountTypes.Percent, Value = 10m,
            StartsAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1), ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(1), UsageLimit = 1
        });
        Assert.Equal("SPRING10", coupon.Code);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var preview = await payments.PreviewCouponAsync(customer.Id, address.Id, "spring10");
        Assert.Equal(3m, preview!.DiscountAmount);
        Assert.Equal(29m, preview.Total);

        var order = await payments.PlaceOrderAsync(customer.Id, address.Id, CheckoutPaymentMethods.CashOnDelivery,
            "SPRING10", "https://promo.localhost/order-confirmation/__ORDER_ID__", "https://promo.localhost/order-confirmation/__ORDER_ID__");
        Assert.Null(order.PaymentUrl);
        Assert.Equal(29m, order.Total);
        var persisted = await db.CustomerOrders.IgnoreQueryFilters().SingleAsync(o => o.Id == order.OrderId);
        Assert.Equal("SPRING10", persisted.CouponCode);
        Assert.Equal(3m, persisted.DiscountAmount);
        Assert.Equal(6, await db.Products.IgnoreQueryFilters().Where(p => p.Id == product.Id).Select(p => p.StockQuantity).SingleAsync());
        Assert.Equal("CashOnDelivery", (await db.PaymentRecords.IgnoreQueryFilters().SingleAsync(p => p.OrderId == order.OrderId)).Provider);
        Assert.Equal(1, await db.OrderCoupons.IgnoreQueryFilters().Where(c => c.Id == coupon.Id).Select(c => c.UsageCount).SingleAsync());
        Assert.Equal("Used", (await db.OrderCouponRedemptions.IgnoreQueryFilters().SingleAsync(r => r.OrderId == order.OrderId)).Status);
        Assert.Empty((await storefront.GetCartAsync(customer.Id)).Items);
        var invoice = await payments.GetInvoicePdfAsync(customer.Id, order.OrderId);
        Assert.NotNull(invoice);
        Assert.StartsWith("%PDF-1.4", Encoding.ASCII.GetString(invoice!, 0, 8));
        Assert.Contains("SPRING10", Encoding.ASCII.GetString(invoice));
        await storefront.AddToCartAsync(customer.Id, product.Id);
        var limitError = await Assert.ThrowsAsync<InvalidOperationException>(() => payments.PreviewCouponAsync(customer.Id, address.Id, "SPRING10"));
        Assert.Contains("usage limit", limitError.Message);
        tenant.TenantId = Guid.NewGuid();
        Assert.Empty(await couponService.GetCouponsAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => payments.GetInvoicePdfAsync(customer.Id, order.OrderId));
    }

    [Fact]
    public async Task Stripe_webhook_signature_amount_and_idempotency_update_the_order_payment()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var tenantId = Guid.NewGuid();
        var tenant = new TenantContext { TenantId = tenantId, Subdomain = "stripe" };
        var email = new FakeOrderEmailService();
        var handler = new FakeStripeHandler();
        var services = CreateServices(connection, tenant, handler, email);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GroceryDbContext>();
        await db.Database.EnsureCreatedAsync();
        var plan = new Plan { Name = "Test", MaxProducts = 20 };
        db.Plans.Add(plan);
        db.Tenants.Add(new Tenant { Id = tenantId, Name = "Stripe Market", Subdomain = "stripe", PlanId = plan.Id, Currency = "USD" });
        var area = new DeliveryArea { TenantId = tenantId, Name = "Central", DeliveryFee = 2m, MinimumOrderAmount = 0m };
        var product = new Product { TenantId = tenantId, Name = "Pear Box", Description = "Fresh", Sku = "PEAR-1", Price = 12m, Unit = "box", StockQuantity = 4 };
        db.DeliveryAreas.Add(area); db.Products.Add(product); await db.SaveChangesAsync();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        await roles.CreateAsync(new IdentityRole<Guid>(RoleNames.Customer));
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var customer = new User { UserName = "card@stripe.test", Email = "card@stripe.test", DisplayName = "Card Buyer", TenantId = tenantId };
        await users.CreateAsync(customer); await users.AddToRoleAsync(customer, RoleNames.Customer);
        var storefront = scope.ServiceProvider.GetRequiredService<CustomerStorefrontService>();
        var address = await storefront.SaveAddressAsync(customer.Id, new AddressDraft
        {
            Label = "Home", RecipientName = "Card Buyer", PhoneNumber = "+1 555 000 4444",
            AddressLine1 = "4 Stripe Road", City = "Los Angeles", Country = "United States", DeliveryAreaId = area.Id
        });
        await storefront.AddToCartAsync(customer.Id, product.Id, 2);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var checkout = await payments.PlaceOrderAsync(customer.Id, address.Id, CheckoutPaymentMethods.Stripe, null,
            "https://stripe.localhost/order-confirmation/__ORDER_ID__?session_id={CHECKOUT_SESSION_ID}",
            "https://stripe.localhost/order-confirmation/__ORDER_ID__?payment=cancelled");
        Assert.StartsWith("https://checkout.stripe.com/", checkout.PaymentUrl);
        var payment = await db.PaymentRecords.IgnoreQueryFilters().SingleAsync(p => p.OrderId == checkout.OrderId);
        Assert.Equal("cs_unit_123", payment.ProviderReference);
        Assert.Contains(checkout.OrderId.ToString(), handler.LastForm!);

        var eventJson = JsonSerializer.Serialize(new
        {
            id = "evt_unit_123", type = "checkout.session.completed",
            data = new { @object = new
            {
                id = payment.ProviderReference, payment_status = "paid", payment_intent = "pi_unit_123",
                amount_total = 2600, currency = "usd",
                metadata = new { tenant_id = tenantId, order_id = checkout.OrderId, payment_record_id = payment.Id }
            } }
        });
        var payload = Encoding.UTF8.GetBytes(eventJson);
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var signed = Encoding.UTF8.GetBytes(timestamp.ToString() + "." + eventJson);
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes("whsec_test"), signed)).ToLowerInvariant();
        var header = $"t={timestamp},v1={signature}";
        tenant.TenantId = null; // platform-host callback resolves the signed tenant_id before tenant-filtered persistence.
        tenant.Subdomain = null;
        Assert.True(await payments.HandleStripeWebhookAsync(payload, header));
        Assert.True(await payments.HandleStripeWebhookAsync(payload, header));
        db.ChangeTracker.Clear();
        var finalOrder = await db.CustomerOrders.IgnoreQueryFilters().SingleAsync(o => o.Id == checkout.OrderId);
        var finalPayment = await db.PaymentRecords.IgnoreQueryFilters().SingleAsync(p => p.Id == payment.Id);
        Assert.Equal("Paid", finalOrder.PaymentStatus);
        Assert.Equal(PaymentStatuses.Succeeded, finalPayment.Status);
        Assert.Equal("pi_unit_123", finalPayment.PaymentIntentId);
        Assert.Equal(1, await db.PaymentWebhookEvents.IgnoreQueryFilters().CountAsync(e => e.ProviderEventId == "evt_unit_123"));
        Assert.Equal(2, await db.CustomerOrderStatusHistory.IgnoreQueryFilters().CountAsync(h => h.OrderId == checkout.OrderId));
        Assert.Equal(1, email.ReceiptCount);
        var bad = Assert.ThrowsAsync<UnauthorizedAccessException>(() => payments.HandleStripeWebhookAsync(payload, $"t={timestamp},v1=00"));
        await bad;
    }

    private static ServiceCollection CreateServices(SqliteConnection connection, TenantContext tenant,
        FakeStripeHandler handler, FakeOrderEmailService? email = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<ITenantContext>(_ => tenant);
        services.AddDbContext<GroceryDbContext>(o => o.UseSqlite(connection));
        services.AddScoped<IDbContextFactory<GroceryDbContext>, TenantDbContextFactory>();
        services.AddIdentityCore<User>().AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<GroceryDbContext>();
        services.AddScoped<CustomerStorefrontService>();
        services.AddScoped<ICouponManagementService, CouponManagementService>();
        services.AddScoped<IPaymentService, StripePaymentService>();
        services.AddSingleton<IOrderEmailService>(email ?? new FakeOrderEmailService());
        services.AddScoped<InvoicePdfGenerator>();
        services.AddSingleton<IOptions<StripeOptions>>(Options.Create(new StripeOptions { SecretKey = "sk_test_unit", WebhookSecret = "whsec_test" }));
        services.AddSingleton<IHttpClientFactory>(new TestHttpClientFactory(handler));
        return services;
    }

    private sealed class FakeOrderEmailService : IOrderEmailService
    {
        public int ReceiptCount { get; private set; }
        public Task SendReceiptBestEffortAsync(Guid orderId, CancellationToken ct = default) { ReceiptCount++; return Task.CompletedTask; }
        public Task SendStatusUpdateBestEffortAsync(Guid orderId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class TestHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        private readonly HttpClient _client = new(handler) { BaseAddress = new Uri("https://api.stripe.com/") };
        public HttpClient CreateClient(string name) => _client;
    }

    private sealed class FakeStripeHandler : HttpMessageHandler
    {
        public string? LastForm { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastForm = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var response = JsonSerializer.Serialize(new { id = "cs_unit_123", url = "https://checkout.stripe.com/c/pay/cs_unit_123" });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }
}
