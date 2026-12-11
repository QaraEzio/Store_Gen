using GrocerySaaS.Application.Tenancy;

namespace GrocerySaaS.Api.Middleware;

public sealed class TenantResolutionMiddleware(
    RequestDelegate next,
    IConfiguration configuration,
    IHostEnvironment environment)
{
    private readonly string _rootDomain = (configuration["Tenant:RootDomain"] ?? "yourbrand.com")
        .Trim('.').ToLowerInvariant();
    private readonly string _platformHost = (configuration["Tenant:PlatformHost"] ?? "admin.yourbrand.com")
        .TrimEnd('.').ToLowerInvariant();

    public async Task InvokeAsync(HttpContext httpContext, ITenantContext tenantContext, ITenantResolver resolver)
    {
        if (httpContext.Request.Path.StartsWithSegments("/health") ||
            httpContext.Request.Path.StartsWithSegments("/api/payments/stripe/webhook"))
        {
            // Stripe webhooks use a single platform endpoint; a verified tenant_id in the signed event selects the tenant.
            await next(httpContext);
            return;
        }

        var host = httpContext.Request.Host.Host.TrimEnd('.').ToLowerInvariant();
        if (host == _platformHost ||
            (environment.IsDevelopment() && host is "localhost" or "admin.localhost"))
        {
            // Platform portal requests intentionally have no tenant context.
            await next(httpContext);
            return;
        }

        var subdomain = GetSubdomain(host);
        if (subdomain is null)
        {
            await WriteNotFoundAsync(httpContext, "Store subdomain was not found.");
            return;
        }

        var tenant = await resolver.FindActiveBySubdomainAsync(subdomain, httpContext.RequestAborted);
        if (tenant is null)
        {
            await WriteNotFoundAsync(httpContext, "Store was not found or is inactive.");
            return;
        }

        tenantContext.TenantId = tenant.Id;
        tenantContext.Subdomain = tenant.Subdomain;
        httpContext.Items["StoreName"] = tenant.Name;
        await next(httpContext);
    }

    private string? GetSubdomain(string host)
    {
        if (host.EndsWith(".localhost", StringComparison.Ordinal))
        {
            var localPrefix = host[..^".localhost".Length];
            return IsValidSubdomain(localPrefix) ? localPrefix : null;
        }

        var suffix = "." + _rootDomain;
        if (!host.EndsWith(suffix, StringComparison.Ordinal)) return null;
        var prefix = host[..^suffix.Length];
        return !prefix.Contains('.') && IsValidSubdomain(prefix) ? prefix : null;
    }

    private static bool IsValidSubdomain(string value) =>
        value.Length is > 0 and <= 63 && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private static async Task WriteNotFoundAsync(HttpContext context, string message)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsJsonAsync(new { error = message });
    }
}
