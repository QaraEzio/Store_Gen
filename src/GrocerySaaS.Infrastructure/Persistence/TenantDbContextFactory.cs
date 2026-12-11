using GrocerySaaS.Application.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.Infrastructure.Persistence;

/// <summary>Creates isolated contexts while reusing the current request/circuit tenant context.</summary>
public sealed class TenantDbContextFactory(DbContextOptions<GroceryDbContext> options, ITenantContext tenantContext)
    : IDbContextFactory<GroceryDbContext>
{
    public GroceryDbContext CreateDbContext() => new(options, tenantContext);
    public Task<GroceryDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(CreateDbContext());
}
