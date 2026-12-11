namespace GrocerySaaS.Application.Payments;

public interface ICouponManagementService
{
    Task<IReadOnlyList<CouponView>> GetCouponsAsync(CancellationToken ct = default);
    Task<CouponView> SaveCouponAsync(CouponDraft draft, CancellationToken ct = default);
    Task<CouponView> SetCouponActiveAsync(Guid id, bool active, CancellationToken ct = default);
}
