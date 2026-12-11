namespace GrocerySaaS.SuperAdmin.Services;

public interface IPlatformEmailSender
{
    Task SendAsync(string recipientEmail, string subject, string textBody,
        CancellationToken cancellationToken = default);
}
