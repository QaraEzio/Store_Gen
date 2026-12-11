using GrocerySaaS.Application.Payments;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Infrastructure.Persistence;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace GrocerySaaS.Infrastructure.Payments;

public sealed class OrderEmailService(IDbContextFactory<GroceryDbContext> contextFactory,
    ITenantContext tenantContext, InvoicePdfGenerator pdfGenerator, IOptions<SmtpEmailOptions> options,
    ILogger<OrderEmailService> logger) : IOrderEmailService
{
    private Guid TenantId => tenantContext.TenantId ?? throw new InvalidOperationException("Resolved store tenant required.");

    public async Task SendStatusUpdateBestEffortAsync(Guid orderId, CancellationToken ct = default)
    {
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            var order = await db.CustomerOrders.AsNoTracking().Include(o => o.Customer)
                .SingleOrDefaultAsync(o => o.Id == orderId, ct);
            if (order is null || string.IsNullOrWhiteSpace(order.Customer.Email)) return;
            var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == TenantId, ct);
            if (tenant is null) return;
            var text = $"Hi {order.Customer.DisplayName},\n\nYour order {order.OrderNumber} is now {order.Status}. " +
                $"Payment status: {order.PaymentStatus}. Total: {order.Total:N2} {tenant.Currency}.\n\n" +
                "Sign in to your account to view the latest order timeline.";
            await SendMessageAsync(order.Customer.Email, $"Order {order.OrderNumber} update · {tenant.Name}", text, null, ct);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Best-effort status email failed for order {OrderId}", orderId); }
    }

    public async Task SendReceiptBestEffortAsync(Guid orderId, CancellationToken ct = default)
    {
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            var order = await db.CustomerOrders.AsNoTracking().Include(o => o.Customer).Include(o => o.Items)
                .SingleOrDefaultAsync(o => o.Id == orderId, ct);
            if (order is null || string.IsNullOrWhiteSpace(order.Customer.Email)) return;
            var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == TenantId, ct);
            if (tenant is null) return;
            var invoice = new InvoiceDocument(tenant.Name, tenant.ContactEmail ?? "", tenant.ContactPhone ?? "",
                tenant.Currency, order.OrderNumber, order.CreatedAtUtc, order.PaymentMethod, order.PaymentStatus,
                order.Customer.DisplayName, order.Customer.Email, order.RecipientName, order.PhoneNumber,
                order.AddressLine1, order.AddressLine2, order.City, order.Region, order.PostalCode,
                order.Country, order.DeliveryAreaName, order.Items.OrderBy(i => i.ProductName)
                    .Select(i => new InvoiceLine(i.ProductName, i.Unit, i.Quantity, i.UnitPrice, i.LineTotal)).ToArray(),
                order.Subtotal, order.DiscountAmount, order.CouponCode, order.DeliveryFee, order.Total);
            var pdf = pdfGenerator.Generate(invoice);
            var text = $"Hi {order.Customer.DisplayName},\n\nYour order {order.OrderNumber} is recorded.\n" +
                $"Payment: {order.PaymentMethod} ({order.PaymentStatus}). Total: {order.Total:N2} {tenant.Currency}.\n" +
                "Your invoice is attached as a PDF.\n\nThank you for shopping with us.";
            await SendMessageAsync(order.Customer.Email, $"Order {order.OrderNumber} · {tenant.Name}", text,
                ($"invoice-{order.OrderNumber}.pdf", pdf), ct);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Best-effort order email failed for order {OrderId} in tenant {TenantId}", orderId, TenantId); }
    }

    private async Task SendMessageAsync(string recipient, string subject, string text,
        (string FileName, byte[] Bytes)? attachment, CancellationToken ct)
    {
        var settings = options.Value;
        if (!Enum.TryParse<SecureSocketOptions>(settings.Security, true, out var security))
            throw new InvalidOperationException("Email:Smtp:Security must be None, StartTls, or SslOnConnect.");
        if (!string.IsNullOrWhiteSpace(settings.UserName) && security is not SecureSocketOptions.StartTls and not SecureSocketOptions.SslOnConnect)
            throw new InvalidOperationException("SMTP authentication requires TLS.");
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        message.To.Add(MailboxAddress.Parse(recipient));
        message.Subject = subject;
        if (attachment is null) message.Body = new TextPart("plain") { Text = text };
        else
        {
            var body = new BodyBuilder { TextBody = text };
            body.Attachments.Add(attachment.Value.FileName, attachment.Value.Bytes, new ContentType("application", "pdf"));
            message.Body = body.ToMessageBody();
        }
        using var client = new SmtpClient();
        await client.ConnectAsync(settings.Host, settings.Port, security, ct);
        if (!string.IsNullOrWhiteSpace(settings.UserName))
        {
            if (string.IsNullOrWhiteSpace(settings.Password)) throw new InvalidOperationException("Email:Smtp:Password is required when SMTP authentication is enabled.");
            await client.AuthenticateAsync(settings.UserName, settings.Password, ct);
        }
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }
}
