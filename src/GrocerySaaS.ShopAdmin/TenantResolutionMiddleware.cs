using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Infrastructure.Tenancy;

namespace GrocerySaaS.ShopAdmin;

/// <summary>Resolves every shop-admin HTTP request from exactly one store subdomain before auth or data access.</summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next, IConfiguration configuration, IHostEnvironment environment)
{
    private readonly string rootDomain = (configuration["Tenant:RootDomain"] ?? "yourbrand.com").Trim('.').ToLowerInvariant();
    public async Task InvokeAsync(HttpContext context, ITenantContext tenantContext, ITenantResolver resolver)
    {
        if (context.Request.Path.StartsWithSegments("/health")) { await next(context); return; }
        var host = context.Request.Host.Host.TrimEnd('.').ToLowerInvariant();
        string? subdomain;
        if (environment.IsDevelopment() && host.EndsWith(".localhost", StringComparison.Ordinal))
            subdomain = host[..^".localhost".Length];
        else
        {
            var suffix = "." + rootDomain;
            subdomain = host.EndsWith(suffix, StringComparison.Ordinal) ? host[..^suffix.Length] : null;
            if (subdomain?.Contains('.') == true) subdomain = null;
        }
        if (subdomain is null || subdomain.Length is 0 or > 63 ||
            subdomain.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new { error = "Open this portal from your store subdomain." });
            return;
        }

        var tenant = await resolver.FindActiveBySubdomainAsync(subdomain, context.RequestAborted);
        if (tenant is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new { error = "This store was not found or is inactive." });
            return;
        }
        tenantContext.TenantId = tenant.Id;
        tenantContext.Subdomain = tenant.Subdomain;
        context.Items["ResolvedTenantId"] = tenant.Id;
        context.Items["ResolvedSubdomain"] = tenant.Subdomain;
        context.Items["StoreName"] = tenant.Name;
        await next(context);
    }
}
