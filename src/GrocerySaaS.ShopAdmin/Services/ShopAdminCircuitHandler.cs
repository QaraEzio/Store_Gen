using System.Security.Claims;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Users;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace GrocerySaaS.ShopAdmin.Services;

/// <summary>Copies the resolved tenant into the Blazor circuit scope before interactive events call services.</summary>
public sealed class ShopAdminCircuitHandler(ITenantContext tenantContext, IHttpContextAccessor httpContextAccessor,
    AuthenticationStateProvider authenticationStateProvider) : CircuitHandler
{
    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        var auth = await authenticationStateProvider.GetAuthenticationStateAsync();
        var rawId = httpContextAccessor.HttpContext?.Items["ResolvedTenantId"]?.ToString();
        if (tenantContext.TenantId is null && Guid.TryParse(rawId, out var tenantId))
        {
            tenantContext.TenantId = tenantId;
            tenantContext.Subdomain = httpContextAccessor.HttpContext?.Items["ResolvedSubdomain"]?.ToString();
        }
        // A signed shop-admin ticket is the fallback when SignalR no longer exposes request Items.
        if (tenantContext.TenantId is null && Guid.TryParse(auth.User.FindFirstValue("tenant_id"), out tenantId))
            tenantContext.TenantId = tenantId;
        if (auth.User.Identity?.IsAuthenticated == true &&
            Guid.TryParse(auth.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) &&
            Guid.TryParse(auth.User.FindFirstValue("tenant_id"), out var actorTenant) && actorTenant == tenantContext.TenantId)
        {
            tenantContext.ActorUserId = actorId;
            tenantContext.ActorName = auth.User.Identity.Name ?? actorId.ToString("N");
            tenantContext.ActorRole = auth.User.IsInRole(RoleNames.ShopAdmin) ? RoleNames.ShopAdmin : "Authenticated";
        }
    }
}
