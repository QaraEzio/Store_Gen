using GrocerySaaS.Domain.Invitations;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.SuperAdmin.Services;

public sealed class StoreService(IDbContextFactory<GroceryDbContext> contextFactory)
{
    public async Task<PagedResult<StoreRow>> SearchAsync(
        string? search,
        int page,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 50);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var query = db.Tenants.AsNoTracking();
        var term = search?.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(term))
            query = query.Where(t => t.Name.ToLower().Contains(term) || t.Subdomain.ToLower().Contains(term));

        var total = await query.CountAsync(cancellationToken);
        var stores = await query.OrderBy(t => t.Name)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(t => new StoreRow(t.Id, t.Name, t.Subdomain, "", t.IsActive, t.Currency,
                t.PrimaryColor, t.SecondaryColor, t.LogoPath, null, null, t.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        if (stores.Count == 0) return new PagedResult<StoreRow>(stores, page, pageSize, total);
        var ids = stores.Select(s => s.Id).ToArray();
        var planIds = await db.Tenants.AsNoTracking().Where(t => ids.Contains(t.Id))
            .Select(t => t.PlanId).Distinct().ToListAsync(cancellationToken);
        var planNames = await db.Plans.AsNoTracking().Where(p => planIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);
        var tenantPlans = await db.Tenants.AsNoTracking().Where(t => ids.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.PlanId, cancellationToken);
        var latestInvites = await db.Invitations.IgnoreQueryFilters().AsNoTracking()
            .Where(i => ids.Contains(i.TenantId))
            .OrderByDescending(i => i.CreatedAtUtc)
            .Select(i => new { i.TenantId, i.Status, i.ExpiresAtUtc, i.CreatedAtUtc })
            .ToListAsync(cancellationToken);

        var latestByTenant = latestInvites.GroupBy(x => x.TenantId)
            .ToDictionary(group => group.Key, group => group.First());
        var rows = stores.Select(store =>
        {
            var invite = latestByTenant.GetValueOrDefault(store.Id);
            var status = invite is null ? null : invite.Status switch
            {
                InvitationStatus.Accepted => "Accepted",
                InvitationStatus.Cancelled => "Cancelled",
                InvitationStatus.Pending when invite.ExpiresAtUtc <= DateTimeOffset.UtcNow => "Expired",
                _ => "Pending"
            };
            var planName = planNames.GetValueOrDefault(tenantPlans.GetValueOrDefault(store.Id), "Unknown plan");
            return store with
            {
                PlanName = planName,
                LatestInviteStatus = status,
                InviteExpiresAtUtc = invite?.ExpiresAtUtc
            };
        }).ToArray();
        return new PagedResult<StoreRow>(rows, page, pageSize, total);
    }

    public async Task<StoreHeader?> GetHeaderAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Tenants.AsNoTracking().Where(t => t.Id == id)
            .Select(t => new StoreHeader(t.Id, t.Name, t.Subdomain, t.IsActive))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<StoreDraft?> GetDraftAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (tenant is null) return null;
        return new StoreDraft
        {
            Name = tenant.Name,
            Subdomain = tenant.Subdomain,
            PlanId = tenant.PlanId,
            PrimaryColor = tenant.PrimaryColor,
            SecondaryColor = tenant.SecondaryColor,
            Currency = tenant.Currency,
            ContactEmail = tenant.ContactEmail,
            ContactPhone = tenant.ContactPhone
        };
    }

    public async Task<string?> GetLogoPathAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Tenants.AsNoTracking().Where(t => t.Id == id)
            .Select(t => t.LogoPath).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> IsSubdomainAvailableAsync(
        string subdomain,
        Guid? excludingTenantId = null,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeSubdomain(subdomain);
        if (!IsValidSubdomain(normalized)) return false;
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var query = db.Tenants.Where(t => t.Subdomain.ToLower() == normalized);
        if (excludingTenantId is Guid currentId) query = query.Where(t => t.Id != currentId);
        return !await query.AnyAsync(cancellationToken);
    }

    public async Task<Guid> SaveAsync(StoreDraft draft, string? logoPath, Guid? id = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(draft.Name) || draft.Name.Trim().Length is < 2 or > 120)
            throw new InvalidOperationException("Store name must be between 2 and 120 characters.");
        if (!IsHexColor(draft.PrimaryColor) || !IsHexColor(draft.SecondaryColor))
            throw new InvalidOperationException("Choose valid six-digit hex colors.");
        if (!new[] { "USD", "EUR", "GBP", "CAD", "AUD", "MMK" }.Contains(draft.Currency.ToUpperInvariant()))
            throw new InvalidOperationException("Choose a supported currency.");
        var subdomain = NormalizeSubdomain(draft.Subdomain);
        if (!IsValidSubdomain(subdomain)) throw new InvalidOperationException("The subdomain format is invalid.");
        if (!await IsSubdomainAvailableAsync(subdomain, id, cancellationToken))
            throw new InvalidOperationException("That subdomain is already in use.");

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var selectedPlan = await db.Plans.AsNoTracking().SingleOrDefaultAsync(p => p.Id == draft.PlanId, cancellationToken)
            ?? throw new InvalidOperationException("Choose an existing subscription plan.");

        Tenant tenant;
        if (id is Guid tenantId)
        {
            tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Id == tenantId, cancellationToken)
                ?? throw new KeyNotFoundException("Store not found.");
            if (!selectedPlan.IsActive && tenant.PlanId != selectedPlan.Id)
                throw new InvalidOperationException("Choose an active subscription plan.");
        }
        else
        {
            if (!selectedPlan.IsActive) throw new InvalidOperationException("Choose an active subscription plan.");
            tenant = new Tenant();
            db.Tenants.Add(tenant);
        }

        tenant.Name = draft.Name.Trim();
        tenant.Subdomain = subdomain;
        tenant.PlanId = draft.PlanId;
        tenant.PrimaryColor = draft.PrimaryColor.ToLowerInvariant();
        tenant.SecondaryColor = draft.SecondaryColor.ToLowerInvariant();
        tenant.Currency = draft.Currency.ToUpperInvariant();
        tenant.ContactEmail = string.IsNullOrWhiteSpace(draft.ContactEmail) ? null : draft.ContactEmail.Trim();
        tenant.ContactPhone = string.IsNullOrWhiteSpace(draft.ContactPhone) ? null : draft.ContactPhone.Trim();
        if (!string.IsNullOrWhiteSpace(logoPath)) tenant.LogoPath = logoPath;
        await db.SaveChangesAsync(cancellationToken);
        return tenant.Id;
    }

    public async Task SetActiveAsync(Guid id, bool active, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException("Store not found.");
        tenant.IsActive = active;
        tenant.SuspendedAtUtc = active ? null : DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public static string NormalizeSubdomain(string? subdomain) => (subdomain ?? string.Empty).Trim().ToLowerInvariant();

    private static bool IsHexColor(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value[1..].All(Uri.IsHexDigit);

    private static bool IsValidSubdomain(string value) =>
        value.Length is > 0 and <= 63 &&
        char.IsAsciiLetterOrDigit(value[0]) && char.IsAsciiLetterOrDigit(value[^1]) &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
}
