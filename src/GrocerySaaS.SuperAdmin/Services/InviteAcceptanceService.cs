using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Invitations;
using GrocerySaaS.Domain.Users;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.SuperAdmin.Services;

public sealed class InviteAcceptanceService(
    GroceryDbContext db,
    ITenantContext tenantContext,
    UserManager<User> userManager)
{
    public async Task<InvitationPreview?> GetPreviewAsync(string? rawToken,
        CancellationToken cancellationToken = default)
    {
        if (!TryHash(rawToken, out var hash)) return null;
        var invitation = await db.Invitations.IgnoreQueryFilters().AsNoTracking()
            .Where(i => i.TokenHash == hash && i.Status == InvitationStatus.Pending)
            .Select(i => new { i.Id, i.TenantId, i.Email, i.ExpiresAtUtc })
            .SingleOrDefaultAsync(cancellationToken);
        if (invitation is null || invitation.ExpiresAtUtc <= DateTimeOffset.UtcNow) return null;

        var tenant = await db.Tenants.AsNoTracking().Where(t => t.Id == invitation.TenantId)
            .Select(t => new { t.Name, t.Subdomain })
            .SingleOrDefaultAsync(cancellationToken);
        return tenant is null ? null : new InvitationPreview(invitation.Id, tenant.Name, tenant.Subdomain,
            invitation.Email, invitation.ExpiresAtUtc);
    }

    public async Task AcceptAsync(string rawToken, string password,
        CancellationToken cancellationToken = default)
    {
        if (!TryHash(rawToken, out var hash))
            throw new InvalidOperationException("This invitation link is invalid or has expired.");

        var invite = await db.Invitations.IgnoreQueryFilters()
            .Where(i => i.TokenHash == hash && i.Status == InvitationStatus.Pending)
            .Select(i => new { i.Id, i.TenantId, i.Email, i.ExpiresAtUtc })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("This invitation link is invalid, expired, or already used.");
        if (invite.ExpiresAtUtc <= DateTimeOffset.UtcNow)
            throw new InvalidOperationException("This invitation link is invalid, expired, or already used.");

        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == invite.TenantId,
            cancellationToken);
        if (tenant is null || !tenant.IsActive)
            throw new InvalidOperationException("This store is not currently accepting invitations.");

        var previousTenantId = tenantContext.TenantId;
        var previousSubdomain = tenantContext.Subdomain;
        try
        {
            // The token proves authorization for this one tenant. Set the request tenant before
            // Identity reads/writes so its global filter and save guard remain active.
            tenantContext.TenantId = tenant.Id;
            tenantContext.Subdomain = tenant.Subdomain;
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Atomically claim the one-time invite. Concurrent submissions cannot both accept it.
            var claimed = await db.Invitations.IgnoreQueryFilters()
                .Where(i => i.Id == invite.Id && i.Status == InvitationStatus.Pending)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(i => i.Status, InvitationStatus.Accepted)
                    .SetProperty(i => i.AcceptedAtUtc, DateTimeOffset.UtcNow), cancellationToken);
            if (claimed != 1)
                throw new InvalidOperationException("This invitation has already been used or has expired.");
            if (invite.ExpiresAtUtc <= DateTimeOffset.UtcNow)
                throw new InvalidOperationException("This invitation has expired.");

            var user = new User
            {
                UserName = invite.Email,
                Email = invite.Email,
                EmailConfirmed = true,
                DisplayName = invite.Email,
                IsActive = true
            };
            var createResult = await userManager.CreateAsync(user, password);
            EnsureSucceeded(createResult, "The password could not be accepted");

            var roleResult = await userManager.AddToRoleAsync(user, RoleNames.ShopAdmin);
            EnsureSucceeded(roleResult, "The shop administrator role could not be assigned");
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            tenantContext.TenantId = previousTenantId;
            tenantContext.Subdomain = previousSubdomain;
        }
    }

    private static bool TryHash(string? token, out string hash)
    {
        hash = string.Empty;
        if (string.IsNullOrWhiteSpace(token) || token.Length > 128) return false;
        hash = InvitationAdminService.HashToken(token);
        return true;
    }

    private static void EnsureSucceeded(IdentityResult result, string message)
    {
        if (result.Succeeded) return;
        var details = string.Join("; ", result.Errors.Select(error => error.Description));
        throw new InvalidOperationException($"{message}: {details}");
    }
}
