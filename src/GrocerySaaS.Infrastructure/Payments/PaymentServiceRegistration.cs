using GrocerySaaS.Application.Payments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GrocerySaaS.Infrastructure.Payments;

public static class PaymentServiceRegistration
{
    public static IServiceCollection AddPhase7Payments(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<StripeOptions>(configuration.GetSection("Stripe"));
        services.Configure<SmtpEmailOptions>(configuration.GetSection("Email:Smtp"));
        services.AddHttpClient("Stripe", client =>
        {
            client.BaseAddress = new Uri("https://api.stripe.com/");
            client.Timeout = TimeSpan.FromSeconds(25);
        });
        services.AddScoped<InvoicePdfGenerator>();
        services.AddScoped<IOrderEmailService, OrderEmailService>();
        services.AddScoped<IPaymentService, StripePaymentService>();
        services.AddScoped<ICouponManagementService, CouponManagementService>();
        return services;
    }
}
