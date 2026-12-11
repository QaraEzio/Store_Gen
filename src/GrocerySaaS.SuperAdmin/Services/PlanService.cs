using System.Text.Json;
using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.SuperAdmin.Services;

public sealed class PlanService(IDbContextFactory<GroceryDbContext> contextFactory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<PlanRow>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var plans = await db.Plans.AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);
        var counts = await db.Tenants.AsNoTracking()
            .GroupBy(t => t.PlanId)
            .Select(group => new { PlanId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(x => x.PlanId, x => x.Count, cancellationToken);

        return plans.Select(plan =>
        {
            var features = ReadFeatures(plan.FeaturesJson);
            return new PlanRow(plan.Id, plan.Name, plan.MaxProducts, plan.MaxDeliveryMen,
                plan.MonthlyPrice, features.Coupons, features.Reports, features.OnlinePayments,
                plan.IsActive, counts.GetValueOrDefault(plan.Id));
        }).ToArray();
    }

    public async Task<PlanDraft?> GetDraftAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var plan = await db.Plans.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (plan is null) return null;
        var features = ReadFeatures(plan.FeaturesJson);
        return new PlanDraft
        {
            Id = plan.Id,
            Name = plan.Name,
            MaxProducts = plan.MaxProducts,
            MaxDeliveryMen = plan.MaxDeliveryMen,
            MonthlyPrice = plan.MonthlyPrice,
            Coupons = features.Coupons,
            Reports = features.Reports,
            OnlinePayments = features.OnlinePayments,
            IsActive = plan.IsActive
        };
    }

    public async Task SaveAsync(PlanDraft draft, CancellationToken cancellationToken = default)
    {
        var name = draft.Name.Trim();
        if (name.Length is < 2 or > 80 || draft.MaxProducts < 1 || draft.MaxDeliveryMen < 0 || draft.MonthlyPrice < 0)
            throw new InvalidOperationException("Plan name, limits, or price are outside the allowed range.");
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var duplicate = await db.Plans.AnyAsync(p => p.Name.ToLower() == name.ToLower() && p.Id != draft.Id,
            cancellationToken);
        if (duplicate) throw new InvalidOperationException("A plan with this name already exists.");

        Plan plan;
        if (draft.Id is Guid id)
        {
            plan = await db.Plans.SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
                ?? throw new KeyNotFoundException("Plan not found.");
        }
        else
        {
            plan = new Plan();
            db.Plans.Add(plan);
        }

        plan.Name = name;
        plan.MaxProducts = draft.MaxProducts;
        plan.MaxDeliveryMen = draft.MaxDeliveryMen;
        plan.MonthlyPrice = draft.MonthlyPrice;
        plan.IsActive = draft.IsActive;
        plan.FeaturesJson = JsonSerializer.Serialize(new FeatureFlags(draft.Coupons, draft.Reports, draft.OnlinePayments), JsonOptions);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static FeatureFlags ReadFeatures(string? json)
    {
        try { return JsonSerializer.Deserialize<FeatureFlags>(json ?? "{}", JsonOptions) ?? new(false, false, false); }
        catch (JsonException) { return new(false, false, false); }
    }

    private sealed record FeatureFlags(bool Coupons, bool Reports, bool OnlinePayments);
}
