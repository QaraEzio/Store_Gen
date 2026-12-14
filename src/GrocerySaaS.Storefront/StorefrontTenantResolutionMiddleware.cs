using GrocerySaaS.Application.Tenancy;

namespace GrocerySaaS.Storefront;

public sealed class StorefrontTenantResolutionMiddleware(RequestDelegate next,
    IConfiguration configuration, IHostEnvironment environment)
{
    private readonly string _rootDomain = (configuration["Tenant:RootDomain"] ?? "yourbrand.com")
        .Trim('.').ToLowerInvariant();
    private readonly bool _isDevelopment = environment.IsDevelopment();
    private readonly string _defaultSubdomain = configuration[
        environment.IsDevelopment() && configuration.GetValue<bool>("Storefront:DemoMode")
            ? "Storefront:DemoSubdomain" : "Storefront:DefaultSubdomain"]
        ?? configuration["Storefront:DemoSubdomain"] ?? "freshmarket";

    public async Task InvokeAsync(HttpContext context, ITenantContext tenantContext, ITenantResolver resolver)
    {
        if (context.Request.Path.StartsWithSegments("/health"))
        {
            await next(context);
            return;
        }
        var host = context.Request.Host.Host.TrimEnd('.').ToLowerInvariant();
        var subdomain = GetSubdomain(host);
        if (subdomain is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsync("Store subdomain was not found.");
            return;
        }
        var tenant = await resolver.FindActiveBySubdomainAsync(subdomain, context.RequestAborted);
        if (tenant is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsync("Store was not found or is inactive.");
            return;
        }
        tenantContext.TenantId = tenant.Id;
        tenantContext.Subdomain = tenant.Subdomain;
        context.Items["StoreName"] = tenant.Name;
        context.Items["ResolvedTenantId"] = tenant.Id.ToString("D");
        context.Items["ResolvedSubdomain"] = tenant.Subdomain;
        await next(context);
    }

    private string? GetSubdomain(string host)
    {
        string? prefix = null;
        if (host.EndsWith(".localhost", StringComparison.Ordinal)) prefix = host[..^".localhost".Length];
        else
        {
            var suffix = "." + _rootDomain;
            if (host.EndsWith(suffix, StringComparison.Ordinal)) prefix = host[..^suffix.Length];
        }
        if (prefix is { Length: > 0 and <= 63 } && !prefix.Contains('.') &&
            prefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return prefix;
        return _isDevelopment ? _defaultSubdomain : null;
    }
}
