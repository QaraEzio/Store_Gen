using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace GrocerySaaS.SuperAdmin.Services;

public sealed class SmtpOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1025;
    public string Security { get; set; } = "None";
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "noreply@yourbrand.com";
    public string FromName { get; set; } = "Grocery Platform";
}

public sealed class MailKitPlatformEmailSender(IOptions<SmtpOptions> options) : IPlatformEmailSender
{
    public async Task SendAsync(string recipientEmail, string subject, string textBody,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (!Enum.TryParse<SecureSocketOptions>(settings.Security, true, out var security))
            throw new InvalidOperationException("Email:Smtp:Security must be None, StartTls, or SslOnConnect.");
        if (!string.IsNullOrWhiteSpace(settings.UserName) && security is not SecureSocketOptions.StartTls and not SecureSocketOptions.SslOnConnect)
            throw new InvalidOperationException("SMTP authentication requires TLS. Set Email:Smtp:Security to StartTls or SslOnConnect.");

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        message.To.Add(MailboxAddress.Parse(recipientEmail));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = textBody };

        using var client = new SmtpClient();
        await client.ConnectAsync(settings.Host, settings.Port, security, cancellationToken);
        if (!string.IsNullOrWhiteSpace(settings.UserName))
        {
            if (string.IsNullOrWhiteSpace(settings.Password))
                throw new InvalidOperationException("Email:Smtp:Password is required when SMTP authentication is enabled.");
            await client.AuthenticateAsync(settings.UserName, settings.Password, cancellationToken);
        }
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}
