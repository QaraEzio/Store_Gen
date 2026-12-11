using System.Security.Claims;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace GrocerySaaS.Infrastructure.Security;

public sealed class ShopTenantRequirement : IAuthorizationRequirement { }

public sealed class ShopTenantAuthorizationHandler(ITenantContext tenantContext)
    : AuthorizationHandler<ShopTenantRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ShopTenantRequirement requirement)
    {
        var rawTenant = context.User.FindFirstValue("tenant_id");
        var isActive = context.User.FindFirstValue("shop_active");
        if (context.User.IsInRole(RoleNames.ShopAdmin) && isActive == "true" && tenantContext.TenantId is Guid tenantId &&
            Guid.TryParse(rawTenant, out var claimTenant) && claimTenant == tenantId)
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

/// <summary>Writes tenant ownership into the auth ticket for per-request role-boundary checks.</summary>
public sealed class TenantClaimsPrincipalFactory(UserManager<User> userManager,
    RoleManager<IdentityRole<Guid>> roleManager, IOptions<IdentityOptions> optionsAccessor)
    : UserClaimsPrincipalFactory<User, IdentityRole<Guid>>(userManager, roleManager, optionsAccessor)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(User user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        if (user.TenantId is Guid tenantId) identity.AddClaim(new Claim("tenant_id", tenantId.ToString("D")));
        identity.AddClaim(new Claim("shop_active", user.IsActive && !user.IsDeleted ? "true" : "false"));
        return identity;
    }
}
