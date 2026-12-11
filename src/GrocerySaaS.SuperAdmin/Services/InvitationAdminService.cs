using System.Security.Cryptography;
using System.Text;
using System.Net.Mail;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Invitations;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.SuperAdmin.Services;

public sealed class InvitationAdminService(
    IDbContextFactory<GroceryDbContext> contextFactory,
    ITenantContext tenantContext,
    IPlatformEmailSender emailSender,
    IConfiguration configuration)
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(48);

    public async Task<IReadOnlyList<InvitationRow>> GetForTenantAsync(Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        var previousId = tenantContext.TenantId;
        var previousSubdomain = tenantContext.Subdomain;
        try
        {
            SetTenantContext(tenantId);
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            var invites = await db.Invitations.IgnoreQueryFilters().AsNoTracking()
                .Where(i => i.TenantId == tenantId)
                .Select(i => new { i.Id, i.Email, i.Status, i.CreatedAtUtc, i.ExpiresAtUtc, i.AcceptedAtUtc, i.CancelledAtUtc })
                .ToListAsync(cancellationToken);
            return invites.OrderByDescending(i => i.CreatedAtUtc).Select(i => new InvitationRow(i.Id, i.Email,
                ToDisplayStatus(i.Status, i.ExpiresAtUtc), i.CreatedAtUtc, i.ExpiresAtUtc,
                i.AcceptedAtUtc, i.CancelledAtUtc)).ToArray();
        }
        finally
        {
            tenantContext.TenantId = previousId;
            tenantContext.Subdomain = previousSubdomain;
        }
    }

    public async Task SendOrResendAsync(Guid tenantId, string email,
        CancellationToken cancellationToken = default)
    {
        if (!MailAddress.TryCreate(email, out var parsedEmail))
            throw new InvalidOperationException("Enter a valid email address.");
        email = parsedEmail.Address.Trim();

        var previousId = tenantContext.TenantId;
        var previousSubdomain = tenantContext.Subdomain;
        string token;
        TenantInviteInfo tenantInfo;
        try
        {
            await using (var platformDb = await contextFactory.CreateDbContextAsync(cancellationToken))
            {
                tenantInfo = await platformDb.Tenants.AsNoTracking()
                    .Where(t => t.Id == tenantId)
                    .Select(t => new TenantInviteInfo(t.Name, t.Subdomain, t.IsActive))
                    .SingleOrDefaultAsync(cancellationToken)
                    ?? throw new KeyNotFoundException("Store not found.");
            }
            if (!tenantInfo.IsActive) throw new InvalidOperationException("Reactivate the store before sending an invitation.");

            SetTenantContext(tenantId, tenantInfo.Subdomain);
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            var normalizedEmail = email.ToUpperInvariant();
            var existing = await db.Users.AnyAsync(u => u.NormalizedEmail == normalizedEmail && !u.IsDeleted,
                cancellationToken);
            if (existing) throw new InvalidOperationException("That email already has an account for this store.");

            var pending = await db.Invitations.IgnoreQueryFilters()
                .Where(i => i.TenantId == tenantId && i.Email.ToLower() == email.ToLower() &&
                    i.Status == InvitationStatus.Pending)
                .ToListAsync(cancellationToken);
            var now = DateTimeOffset.UtcNow;
            foreach (var oldInvite in pending)
            {
                oldInvite.Status = InvitationStatus.Cancelled;
                oldInvite.CancelledAtUtc = now;
            }

            token = CreateToken();
            var invitation = new Invitation
            {
                TenantId = tenantId,
                Email = email,
                TokenHash = HashToken(token),
                Status = InvitationStatus.Pending,
                CreatedAtUtc = now,
                ExpiresAtUtc = now.Add(TokenLifetime)
            };
            db.Invitations.Add(invitation);
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            tenantContext.TenantId = previousId;
            tenantContext.Subdomain = previousSubdomain;
        }

        var baseUrl = (configuration["Portal:PublicBaseUrl"] ?? "http://admin.localhost:8081").TrimEnd('/');
        var inviteUrl = $"{baseUrl}/accept-invite?token={Uri.EscapeDataString(token)}";
        var shopAdminTemplate = configuration["ShopAdmin:PublicBaseUrl"] ?? "http://{subdomain}.localhost:8082";
        var shopAdminUrl = shopAdminTemplate.Replace("{subdomain}", tenantInfo.Subdomain, StringComparison.OrdinalIgnoreCase).TrimEnd('/') + "/auth/login";
        var body = $"Hello,\n\nYou have been invited to set up the shop administrator account for {tenantInfo.Name}.\n\n" +
                   $"Open this one-time link within 48 hours:\n{inviteUrl}\n\n" +
                   $"After setup, sign in to your store admin here:\n{shopAdminUrl}\n\n" +
                   "If you were not expecting this invitation, you can ignore this email.";
        await emailSender.SendAsync(email, $"Set up your {tenantInfo.Name} shop account", body, cancellationToken);
    }

    public async Task CancelAsync(Guid tenantId, Guid invitationId,
        CancellationToken cancellationToken = default)
    {
        var previousId = tenantContext.TenantId;
        var previousSubdomain = tenantContext.Subdomain;
        try
        {
            SetTenantContext(tenantId);
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            var invitation = await db.Invitations.IgnoreQueryFilters()
                .SingleOrDefaultAsync(i => i.Id == invitationId && i.TenantId == tenantId, cancellationToken)
                ?? throw new KeyNotFoundException("Invitation not found.");
            if (invitation.Status != InvitationStatus.Pending)
                throw new InvalidOperationException("Only a pending invitation can be cancelled.");
            invitation.Status = InvitationStatus.Cancelled;
            invitation.CancelledAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            tenantContext.TenantId = previousId;
            tenantContext.Subdomain = previousSubdomain;
        }
    }

    private void SetTenantContext(Guid tenantId, string? subdomain = null)
    {
        tenantContext.TenantId = tenantId;
        if (subdomain is not null) tenantContext.Subdomain = subdomain;
    }

    public static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string CreateToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string ToDisplayStatus(InvitationStatus status, DateTimeOffset expiresAtUtc) => status switch
    {
        InvitationStatus.Accepted => "Accepted",
        InvitationStatus.Cancelled => "Cancelled",
        InvitationStatus.Pending when expiresAtUtc <= DateTimeOffset.UtcNow => "Expired",
        _ => "Pending"
    };

    private sealed record TenantInviteInfo(string Name, string Subdomain, bool IsActive);
}
