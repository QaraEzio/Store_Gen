using System.ComponentModel.DataAnnotations;

namespace GrocerySaaS.Application.Management;

public sealed class DeliveryManDraft
{
    public Guid? Id { get; set; }
    [Required, StringLength(160, MinimumLength = 2)] public string DisplayName { get; set; } = string.Empty;
    [Required, EmailAddress, StringLength(254)] public string Email { get; set; } = string.Empty;
    [StringLength(40)] public string? PhoneNumber { get; set; }
    [StringLength(100)] public string? Password { get; set; }
    public Guid? DeliveryAreaId { get; set; }
}

public sealed record DeliveryManRow(Guid Id, string DisplayName, string Email, string? PhoneNumber,
    Guid? DeliveryAreaId, string? DeliveryAreaName, bool IsActive, DateTimeOffset CreatedAtUtc);

public sealed class DeliveryAreaDraft
{
    public Guid? Id { get; set; }
    [Required, StringLength(120, MinimumLength = 2)] public string Name { get; set; } = string.Empty;
    [StringLength(500)] public string? Description { get; set; }
    [Range(typeof(decimal), "0", "10000000")] public decimal DeliveryFee { get; set; }
    [Range(typeof(decimal), "0", "10000000")] public decimal MinimumOrderAmount { get; set; }
    [Range(0, 1_000_000)] public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed record DeliveryAreaRow(Guid Id, string Name, string? Description, decimal DeliveryFee,
    decimal MinimumOrderAmount, int SortOrder, bool IsActive, int AssignedDeliveryMenCount);

public sealed record CustomerRow(Guid Id, string DisplayName, string Email, string? PhoneNumber,
    bool IsActive, int OrderCount, decimal LifetimeValue, DateTimeOffset? LatestOrderAtUtc, DateTimeOffset CreatedAtUtc);

public sealed record CustomerOrderRow(Guid Id, string OrderNumber, string Status, int ItemCount,
    decimal Subtotal, decimal DeliveryFee, decimal Total, string? DeliveryAreaName, DateTimeOffset CreatedAtUtc);
