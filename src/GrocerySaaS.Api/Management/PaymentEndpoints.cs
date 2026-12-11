using System.Text.Json;
using GrocerySaaS.Application.Payments;

namespace GrocerySaaS.Api.Management;

public static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/payments/stripe/webhook", async (HttpRequest request, IPaymentService payments, CancellationToken ct) =>
        {
            if (!request.Headers.TryGetValue("Stripe-Signature", out var signature) || string.IsNullOrWhiteSpace(signature))
                return Results.BadRequest(new { error = "Missing Stripe-Signature header." });
            if (request.ContentLength is > 1_048_576)
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            await using var stream = new MemoryStream();
            await request.Body.CopyToAsync(stream, ct);
            if (stream.Length > 1_048_576) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            try
            {
                await payments.HandleStripeWebhookAsync(stream.ToArray(), signature.ToString(), ct);
                return Results.Ok(new { received = true });
            }
            catch (UnauthorizedAccessException) { return Results.BadRequest(new { error = "Webhook signature or tenant metadata is invalid." }); }
            catch (JsonException) { return Results.BadRequest(new { error = "Webhook JSON is invalid." }); }
            catch (KeyNotFoundException) { return Results.NotFound(new { error = "Payment attempt was not found." }); }
        }).AllowAnonymous();
        return app;
    }
}
