using GrocerySaaS.Application.Payments;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Orders;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.Infrastructure.Payments;

public sealed class CouponManagementService(IDbContextFactory<GroceryDbContext> contextFactory,
    ITenantContext tenantContext) : ICouponManagementService
{
    private Guid TenantId => tenantContext.TenantId ?? throw new InvalidOperationException("A resolved store tenant is required.");

    public async Task<IReadOnlyList<CouponView>> GetCouponsAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var coupons = await db.OrderCoupons.AsNoTracking().ToListAsync(ct);
        return coupons.OrderByDescending(c => c.CreatedAtUtc).Select(Map).ToArray();
    }

    public async Task<CouponView> SaveCouponAsync(CouponDraft draft, CancellationToken ct = default)
    {
        var code = draft.Code.Trim().ToUpperInvariant();
        if (code.Length is < 3 or > 32 || code.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
            throw new InvalidOperationException("Coupon codes must be 3–32 letters, numbers, hyphens, or underscores.");
        if (draft.DiscountType is not (CouponDiscountTypes.Percent or CouponDiscountTypes.Fixed))
            throw new InvalidOperationException("Choose a percentage or fixed-amount discount.");
        if (draft.DiscountType == CouponDiscountTypes.Percent && draft.Value > 100)
            throw new InvalidOperationException("A percentage coupon cannot exceed 100%.");
        if (draft.Value <= 0 || draft.StartsAtUtc >= draft.ExpiresAtUtc)
            throw new InvalidOperationException("Enter a positive discount value and an end date after the start date.");
        if (draft.UsageLimit is <= 0) throw new InvalidOperationException("Usage limit must be greater than zero, or left blank for unlimited use.");

        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var duplicate = await db.OrderCoupons.AnyAsync(c => c.Code == code && c.Id != (draft.Id ?? Guid.Empty), ct);
        if (duplicate) throw new InvalidOperationException("That coupon code already exists in this store.");
        OrderCoupon coupon;
        if (draft.Id is Guid id)
        {
            coupon = await db.OrderCoupons.SingleOrDefaultAsync(c => c.Id == id, ct)
                ?? throw new KeyNotFoundException("Coupon was not found in this store.");
            coupon.Code = code;
            coupon.DiscountType = draft.DiscountType;
            coupon.Value = decimal.Round(draft.Value, 2, MidpointRounding.AwayFromZero);
            coupon.StartsAtUtc = draft.StartsAtUtc.ToUniversalTime();
            coupon.ExpiresAtUtc = draft.ExpiresAtUtc.ToUniversalTime();
            coupon.UsageLimit = draft.UsageLimit;
            coupon.IsActive = draft.IsActive;
            coupon.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }
        else
        {
            coupon = new OrderCoupon
            {
                TenantId = TenantId, Code = code, DiscountType = draft.DiscountType,
                Value = decimal.Round(draft.Value, 2, MidpointRounding.AwayFromZero),
                StartsAtUtc = draft.StartsAtUtc.ToUniversalTime(), ExpiresAtUtc = draft.ExpiresAtUtc.ToUniversalTime(),
                UsageLimit = draft.UsageLimit, IsActive = draft.IsActive
            };
            db.OrderCoupons.Add(coupon);
        }
        await db.SaveChangesAsync(ct);
        return Map(coupon);
    }

    public async Task<CouponView> SetCouponActiveAsync(Guid id, bool active, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var coupon = await db.OrderCoupons.SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new KeyNotFoundException("Coupon was not found in this store.");
        coupon.IsActive = active;
        coupon.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Map(coupon);
    }

    private static CouponView Map(OrderCoupon c) => new(c.Id, c.Code, c.DiscountType, c.Value,
        c.StartsAtUtc, c.ExpiresAtUtc, c.UsageLimit, c.UsageCount, c.IsActive);
}
