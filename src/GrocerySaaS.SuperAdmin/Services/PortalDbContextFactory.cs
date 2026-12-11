using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.SuperAdmin.Services;

/// <summary>Creates a short-lived context per admin operation, reusing the circuit's tenant context.</summary>
public sealed class PortalDbContextFactory(
    DbContextOptions<GroceryDbContext> options,
    ITenantContext tenantContext) : IDbContextFactory<GroceryDbContext>
{
    public GroceryDbContext CreateDbContext() => new(options, tenantContext);

    public Task<GroceryDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(CreateDbContext());
}
