using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.Infrastructure.Tenancy;

public sealed class EfTenantResolver(GroceryDbContext dbContext) : ITenantResolver
{
    public Task<ResolvedTenant?> FindActiveBySubdomainAsync(
        string subdomain,
        CancellationToken cancellationToken)
    {
        var normalized = subdomain.Trim().ToLowerInvariant();
        return dbContext.Tenants.AsNoTracking()
            .Where(t => t.IsActive && t.Subdomain == normalized)
            .Select(t => new ResolvedTenant(t.Id, t.Name, t.Subdomain))
            .SingleOrDefaultAsync(cancellationToken);
    }
}
