using GrocerySaaS.Domain.Invitations;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.SuperAdmin.Services;

public sealed class DashboardService(IDbContextFactory<GroceryDbContext> contextFactory)
{
    public async Task<DashboardStats> GetStatsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        return new DashboardStats(
            await db.Tenants.CountAsync(cancellationToken),
            await db.Tenants.CountAsync(t => t.IsActive, cancellationToken),
            await db.Tenants.CountAsync(t => !t.IsActive, cancellationToken),
            await db.Plans.CountAsync(cancellationToken),
            await db.Invitations.IgnoreQueryFilters().CountAsync(
                i => i.Status == InvitationStatus.Pending && i.ExpiresAtUtc > now, cancellationToken),
            await db.Invitations.IgnoreQueryFilters().CountAsync(
                i => i.Status == InvitationStatus.Accepted, cancellationToken));
    }
}
