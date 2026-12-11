using System.ComponentModel.DataAnnotations;

namespace GrocerySaaS.SuperAdmin.Services;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
}

public sealed record StoreHeader(Guid Id, string Name, string Subdomain, bool IsActive);

public sealed record StoreRow(
    Guid Id,
    string Name,
    string Subdomain,
    string PlanName,
    bool IsActive,
    string Currency,
    string PrimaryColor,
    string SecondaryColor,
    string? LogoPath,
    string? LatestInviteStatus,
    DateTimeOffset? InviteExpiresAtUtc,
    DateTimeOffset CreatedAtUtc);

public sealed class StoreDraft
{
    [Required, StringLength(120, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [Required, StringLength(63), RegularExpression("^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$", ErrorMessage = "Use lowercase letters, numbers, and hyphens only.")]
    public string Subdomain { get; set; } = string.Empty;

    [Required]
    public Guid PlanId { get; set; }

    [Required, RegularExpression("^#[0-9a-fA-F]{6}$", ErrorMessage = "Enter a valid 6-digit hex color.")]
    public string PrimaryColor { get; set; } = "#166534";

    [Required, RegularExpression("^#[0-9a-fA-F]{6}$", ErrorMessage = "Enter a valid 6-digit hex color.")]
    public string SecondaryColor { get; set; } = "#f59e0b";

    [Required, RegularExpression("^[A-Z]{3}$", ErrorMessage = "Choose a three-letter currency code.")]
    public string Currency { get; set; } = "USD";

    [EmailAddress, StringLength(254)]
    public string? ContactEmail { get; set; }

    [StringLength(40)]
    public string? ContactPhone { get; set; }

    [EmailAddress, StringLength(254)]
    public string? InitialAdminEmail { get; set; }
}

public sealed class PlanDraft
{
    public Guid? Id { get; set; }

    [Required, StringLength(80, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [Range(1, 1_000_000)]
    public int MaxProducts { get; set; } = 500;

    [Range(0, 10_000)]
    public int MaxDeliveryMen { get; set; } = 3;

    [Range(typeof(decimal), "0", "1000000")]
    public decimal MonthlyPrice { get; set; }

    public bool Coupons { get; set; }
    public bool Reports { get; set; } = true;
    public bool OnlinePayments { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed record PlanRow(Guid Id, string Name, int MaxProducts, int MaxDeliveryMen,
    decimal MonthlyPrice, bool Coupons, bool Reports, bool OnlinePayments, bool IsActive, int StoreCount);

public sealed record DashboardStats(int TotalStores, int ActiveStores, int SuspendedStores,
    int TotalPlans, int PendingInvitations, int AcceptedInvitations);

public sealed record InvitationRow(Guid Id, string Email, string Status,
    DateTimeOffset CreatedAtUtc, DateTimeOffset ExpiresAtUtc, DateTimeOffset? AcceptedAtUtc,
    DateTimeOffset? CancelledAtUtc);

public sealed record InvitationPreview(Guid Id, string TenantName, string TenantSubdomain,
    string Email, DateTimeOffset ExpiresAtUtc);
