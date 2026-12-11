using System.Net.Mail;
using GrocerySaaS.Application.Management;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Delivery;
using GrocerySaaS.Domain.Orders;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.Infrastructure.Management;

/// <summary>ShopAdmin-only staff, service-area and customer operations. All reads are tenant-filtered.</summary>
public sealed class StoreManagementService(IDbContextFactory<GroceryDbContext> contextFactory,
    ITenantContext tenantContext, UserManager<User> userManager, RoleManager<IdentityRole<Guid>> roleManager)
{
    private Guid TenantId => tenantContext.TenantId
        ?? throw new InvalidOperationException("A resolved store tenant is required.");

    public async Task<IReadOnlyList<DeliveryManRow>> GetDeliveryMenAsync(CancellationToken ct = default)
    {
        var users = await userManager.GetUsersInRoleAsync(RoleNames.DeliveryMan);
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var ids = users.Where(u => !u.IsDeleted).Select(u => u.DeliveryAreaId).Where(id => id.HasValue)
            .Select(id => id!.Value).Distinct().ToArray();
        var areas = ids.Length == 0 ? new Dictionary<Guid, string>() : await db.DeliveryAreas.AsNoTracking()
            .Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        return users.Where(u => !u.IsDeleted).OrderBy(u => u.DisplayName)
            .Select(u => new DeliveryManRow(u.Id, u.DisplayName, u.Email ?? "", u.PhoneNumber,
                u.DeliveryAreaId, u.DeliveryAreaId is Guid areaId ? areas.GetValueOrDefault(areaId) : null,
                u.IsActive, u.CreatedAtUtc)).ToArray();
    }

    public async Task<DeliveryManRow> CreateDeliveryManAsync(DeliveryManDraft draft, CancellationToken ct = default)
    {
        ValidateDeliveryMan(draft);
        if (string.IsNullOrWhiteSpace(draft.Password))
            throw new InvalidOperationException("Set an initial password for this delivery account. Share it with the driver securely.");
        await EnsureDeliveryAreaAsync(draft.DeliveryAreaId, ct);
        await EnsureDeliveryManCapacityAsync(ct);
        var email = NormalizeEmail(draft.Email);
        if (await userManager.FindByEmailAsync(email) is not null)
            throw new InvalidOperationException("An account with this email already exists in the store.");

        var user = new User
        {
            UserName = email,
            Email = email,
            EmailConfirmed = false,
            DisplayName = draft.DisplayName.Trim(),
            PhoneNumber = Clean(draft.PhoneNumber),
            DeliveryAreaId = draft.DeliveryAreaId,
            IsActive = true
        };
        await ValidatePasswordAsync(user, draft.Password!);
        var created = await userManager.CreateAsync(user, draft.Password!); // Only the hash is persisted; never return the credential.
        EnsureIdentitySuccess(created, "Delivery profile could not be created");
        if (!await roleManager.RoleExistsAsync(RoleNames.DeliveryMan))
        {
            await userManager.DeleteAsync(user);
            throw new InvalidOperationException("The DeliveryMan role is not configured.");
        }
        var roleResult = await userManager.AddToRoleAsync(user, RoleNames.DeliveryMan);
        if (!roleResult.Succeeded)
        {
            await userManager.DeleteAsync(user);
            EnsureIdentitySuccess(roleResult, "Delivery role could not be assigned");
        }
        return (await GetDeliveryMenAsync(ct)).Single(u => u.Id == user.Id);
    }

    public async Task<DeliveryManRow> UpdateDeliveryManAsync(Guid id, DeliveryManDraft draft, CancellationToken ct = default)
    {
        ValidateDeliveryMan(draft);
        await EnsureDeliveryAreaAsync(draft.DeliveryAreaId, ct);
        var user = await FindRoleUserAsync(id, RoleNames.DeliveryMan)
            ?? throw new KeyNotFoundException("Delivery profile was not found in this store.");
        var email = NormalizeEmail(draft.Email);
        var existing = await userManager.FindByEmailAsync(email);
        if (existing is not null && existing.Id != id)
            throw new InvalidOperationException("An account with this email already exists in the store.");
        if (!string.IsNullOrWhiteSpace(draft.Password)) await ValidatePasswordAsync(user, draft.Password);
        if (!string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase)) user.EmailConfirmed = false;
        user.UserName = email;
        user.Email = email;
        user.DisplayName = draft.DisplayName.Trim();
        user.PhoneNumber = Clean(draft.PhoneNumber);
        user.DeliveryAreaId = draft.DeliveryAreaId;
        EnsureIdentitySuccess(await userManager.UpdateAsync(user), "Delivery profile could not be updated");
        if (!string.IsNullOrWhiteSpace(draft.Password))
        {
            var resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
            EnsureIdentitySuccess(await userManager.ResetPasswordAsync(user, resetToken, draft.Password),
                "Delivery profile was saved, but the new password did not meet the account policy.");
        }
        return (await GetDeliveryMenAsync(ct)).Single(u => u.Id == user.Id);
    }

    public async Task<DeliveryManRow> SetDeliveryManActiveAsync(Guid id, bool active, CancellationToken ct = default)
    {
        var user = await FindRoleUserAsync(id, RoleNames.DeliveryMan)
            ?? throw new KeyNotFoundException("Delivery profile was not found in this store.");
        if (active && !user.IsActive) await EnsureDeliveryManCapacityAsync(ct);
        user.IsActive = active;
        EnsureIdentitySuccess(await userManager.UpdateAsync(user), "Delivery profile status could not be updated");
        return (await GetDeliveryMenAsync(ct)).Single(u => u.Id == user.Id);
    }

    public async Task<IReadOnlyList<DeliveryAreaRow>> GetDeliveryAreasAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var areas = await db.DeliveryAreas.AsNoTracking().OrderBy(a => a.SortOrder).ThenBy(a => a.Name)
            .Select(a => new DeliveryAreaRow(a.Id, a.Name, a.Description, a.DeliveryFee,
                a.MinimumOrderAmount, a.SortOrder, a.IsActive, 0)).ToListAsync(ct);
        var ids = areas.Select(a => a.Id).ToArray();
        var counts = await db.Users.AsNoTracking().Where(u => u.DeliveryAreaId != null && ids.Contains(u.DeliveryAreaId.Value) && !u.IsDeleted)
            .GroupBy(u => u.DeliveryAreaId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToListAsync(ct);
        var byId = counts.ToDictionary(x => x.Id, x => x.Count);
        return areas.Select(a => a with { AssignedDeliveryMenCount = byId.GetValueOrDefault(a.Id) }).ToArray();
    }

    public async Task<DeliveryAreaRow> SaveDeliveryAreaAsync(DeliveryAreaDraft draft, CancellationToken ct = default)
    {
        var name = draft.Name.Trim();
        if (name.Length is < 2 or > 120 || (draft.Description?.Length ?? 0) > 500)
            throw new InvalidOperationException("Enter a 2–120 character area name and a description under 500 characters.");
        if (draft.DeliveryFee < 0 || draft.MinimumOrderAmount < 0 || draft.DeliveryFee > 10_000_000 ||
            draft.MinimumOrderAmount > 10_000_000 || draft.SortOrder < 0)
            throw new InvalidOperationException("Fees, minimum order and sort order must be non-negative and within the supported range.");
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        DeliveryArea area;
        if (draft.Id is Guid id)
            area = await db.DeliveryAreas.SingleOrDefaultAsync(a => a.Id == id, ct)
                ?? throw new KeyNotFoundException("Delivery area was not found in this store.");
        else
        {
            area = new DeliveryArea();
            db.DeliveryAreas.Add(area);
        }
        if (await db.DeliveryAreas.AnyAsync(a => a.Id != draft.Id && a.Name.ToLower() == name.ToLower(), ct))
            throw new InvalidOperationException("A delivery area with that name already exists in this store.");
        area.Name = name;
        area.Description = Clean(draft.Description);
        area.DeliveryFee = draft.DeliveryFee;
        area.MinimumOrderAmount = draft.MinimumOrderAmount;
        area.SortOrder = draft.SortOrder;
        area.IsActive = draft.IsActive;
        await db.SaveChangesAsync(ct);
        return (await GetDeliveryAreasAsync(ct)).Single(a => a.Id == area.Id);
    }

    public async Task<IReadOnlyList<CustomerRow>> GetCustomersAsync(string? search = null, CancellationToken ct = default)
    {
        var customers = (await userManager.GetUsersInRoleAsync(RoleNames.Customer)).Where(u => !u.IsDeleted);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            customers = customers.Where(u => (u.DisplayName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (u.Email?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (u.PhoneNumber?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
        }
        var list = customers.ToArray();
        var ids = list.Select(u => u.Id).ToArray();
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var orders = await db.CustomerOrders.AsNoTracking().Where(o => ids.Contains(o.CustomerId))
            .Select(o => new { o.CustomerId, o.Total, o.CreatedAtUtc }).ToListAsync(ct);
        var history = orders.GroupBy(o => o.CustomerId).ToDictionary(g => g.Key,
            g => (Count: g.Count(), Spend: g.Sum(x => x.Total), Latest: (DateTimeOffset?)g.Max(x => x.CreatedAtUtc)));
        return list.OrderBy(u => u.DisplayName).Select(u =>
        {
            var details = history.GetValueOrDefault(u.Id);
            return new CustomerRow(u.Id, u.DisplayName, u.Email ?? "", u.PhoneNumber, u.IsActive,
                details.Count, details.Spend, details.Latest, u.CreatedAtUtc);
        }).ToArray();
    }

    public async Task<IReadOnlyList<CustomerOrderRow>> GetCustomerOrderHistoryAsync(Guid customerId,
        CancellationToken ct = default)
    {
        var customer = await FindRoleUserAsync(customerId, RoleNames.Customer)
            ?? throw new KeyNotFoundException("Customer was not found in this store.");
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var rows = await db.CustomerOrders.AsNoTracking().Where(o => o.CustomerId == customer.Id)
            .Select(o => new CustomerOrderRow(o.Id, o.OrderNumber, o.Status, o.ItemCount, o.Subtotal,
                o.DeliveryFee, o.Total, o.DeliveryArea == null ? null : o.DeliveryArea.Name, o.CreatedAtUtc))
            .ToListAsync(ct);
        return rows.OrderByDescending(o => o.CreatedAtUtc).ToArray();
    }

    public async Task<CustomerRow> SetCustomerBlockedAsync(Guid id, bool blocked, CancellationToken ct = default)
    {
        var customer = await FindRoleUserAsync(id, RoleNames.Customer)
            ?? throw new KeyNotFoundException("Customer was not found in this store.");
        customer.IsActive = !blocked;
        EnsureIdentitySuccess(await userManager.UpdateAsync(customer), "Customer status could not be updated");
        return (await GetCustomersAsync(ct: ct)).Single(u => u.Id == customer.Id);
    }

    private async Task<User?> FindRoleUserAsync(Guid id, string role)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        return user is not null && await userManager.IsInRoleAsync(user, role) ? user : null;
    }

    private async Task EnsureDeliveryAreaAsync(Guid? areaId, CancellationToken ct)
    {
        if (areaId is not Guid id) return;
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        if (!await db.DeliveryAreas.AnyAsync(a => a.Id == id && a.IsActive, ct))
            throw new InvalidOperationException("Choose an active delivery area from this store.");
    }

    private async Task EnsureDeliveryManCapacityAsync(CancellationToken ct)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var max = await (from tenant in db.Tenants
                         join plan in db.Plans on tenant.PlanId equals plan.Id
                         where tenant.Id == TenantId && tenant.IsActive
                         select plan.MaxDeliveryMen).SingleOrDefaultAsync(ct);
        var activeDeliveryMen = (await userManager.GetUsersInRoleAsync(RoleNames.DeliveryMan)).Count(u => u.IsActive && !u.IsDeleted);
        if (activeDeliveryMen >= max)
            throw new InvalidOperationException($"Your plan allows up to {max} active delivery men. Upgrade your plan or deactivate an existing profile.");
    }

    private async Task ValidatePasswordAsync(User user, string password)
    {
        foreach (var validator in userManager.PasswordValidators)
        {
            var result = await validator.ValidateAsync(userManager, user, password);
            if (!result.Succeeded)
                throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
        }
    }

    private static void ValidateDeliveryMan(DeliveryManDraft draft)
    {
        var name = draft.DisplayName?.Trim() ?? "";
        if (name.Length is < 2 or > 160 || draft.PhoneNumber?.Length > 40)
            throw new InvalidOperationException("Enter a 2–160 character name and a phone number under 40 characters.");
        if (!MailAddress.TryCreate(draft.Email, out _)) throw new InvalidOperationException("Enter a valid email address.");
    }

    private static string NormalizeEmail(string? email)
    {
        if (!MailAddress.TryCreate(email?.Trim(), out var address))
            throw new InvalidOperationException("Enter a valid email address.");
        return address.Address;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void EnsureIdentitySuccess(IdentityResult result, string operation)
    {
        if (result.Succeeded) return;
        throw new InvalidOperationException(operation + ": " + string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}
