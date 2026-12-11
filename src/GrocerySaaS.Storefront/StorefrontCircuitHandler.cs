using System.Security.Claims;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Users;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace GrocerySaaS.Storefront;

/// <summary>Restores tenant scope inside the interactive Server circuit from the signed tenant claim.</summary>
public sealed class StorefrontCircuitHandler(ITenantContext tenantContext,
    AuthenticationStateProvider authenticationStateProvider, IHttpContextAccessor httpContextAccessor) : CircuitHandler
{
    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var user = (await authenticationStateProvider.GetAuthenticationStateAsync()).User;
        var rawId = httpContextAccessor.HttpContext?.Items["ResolvedTenantId"]?.ToString();
        if (tenantContext.TenantId is null && Guid.TryParse(rawId, out var requestTenant))
        {
            tenantContext.TenantId = requestTenant;
            tenantContext.Subdomain = httpContextAccessor.HttpContext?.Items["ResolvedSubdomain"]?.ToString();
        }
        if (tenantContext.TenantId is null && user.IsInRole(RoleNames.Customer) && Guid.TryParse(user.FindFirstValue("tenant_id"), out var tenantId))
            tenantContext.TenantId = tenantId;
        if (user.IsInRole(RoleNames.Customer) && Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) &&
            Guid.TryParse(user.FindFirstValue("tenant_id"), out var actorTenant) && actorTenant == tenantContext.TenantId)
        {
            tenantContext.ActorUserId = actorId;
            tenantContext.ActorName = user.Identity?.Name ?? actorId.ToString("N");
            tenantContext.ActorRole = RoleNames.Customer;
        }
    }
}
