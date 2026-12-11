namespace GrocerySaaS.Infrastructure.Payments;

public sealed class SmtpEmailOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1025;
    public string Security { get; set; } = "None";
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "noreply@yourbrand.local";
    public string FromName { get; set; } = "Your Market";
}
