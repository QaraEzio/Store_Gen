using System.ComponentModel.DataAnnotations;
using GrocerySaaS.Domain.Inventory;

namespace GrocerySaaS.ShopAdmin.Services;

public sealed record StoreTheme(string Name, string Subdomain, string PrimaryColor, string SecondaryColor,
    string Currency, string? LogoPath, string? ContactEmail, string? ContactPhone, int MaxProducts, int MaxDeliveryMen);
public sealed record ShopDashboard(int ProductCount, int CategoryCount, int LowStockCount,
    int OutOfStockCount, int MaxProducts, string PlanName, string Currency);
public sealed record CategoryRow(Guid Id, string Name, Guid? ParentCategoryId, string? ParentName,
    string? ImagePath, int SortOrder, bool IsActive, int ProductCount);
public sealed record ProductRow(Guid Id, string Name, string Sku, string CategoryName, string? ImagePath,
    decimal Price, decimal? DiscountPrice, string Unit, int StockQuantity, int LowStockThreshold, int ImageCount);
public sealed record InventoryRow(Guid Id, string ProductName, string Sku, InventoryMovementType Type,
    int QuantityBefore, int QuantityChange, int QuantityAfter, string? Note, DateTimeOffset CreatedAtUtc);
public sealed record ProductImageRow(Guid Id, string Path, bool IsPrimary);
public sealed record SelectOption(Guid Id, string Label);

public sealed class CategoryDraft
{
    public Guid? Id { get; set; }
    [Required, StringLength(120, MinimumLength = 2)] public string Name { get; set; } = string.Empty;
    [StringLength(500)] public string? Description { get; set; }
    public Guid? ParentCategoryId { get; set; }
    [Range(0, 1_000_000)] public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class ProductDraft
{
    public Guid? Id { get; set; }
    [Required, StringLength(200, MinimumLength = 2)] public string Name { get; set; } = string.Empty;
    [StringLength(4000)] public string Description { get; set; } = string.Empty;
    [Required, StringLength(80, MinimumLength = 1)] public string Sku { get; set; } = string.Empty;
    public Guid? CategoryId { get; set; }
    [Range(typeof(decimal), "0.01", "10000000")] public decimal Price { get; set; }
    [Range(typeof(decimal), "0.01", "10000000")] public decimal? DiscountPrice { get; set; }
    [Required, StringLength(32, MinimumLength = 1)] public string Unit { get; set; } = "each";
    [Range(0, 1_000_000)] public int LowStockThreshold { get; set; } = 5;
    [Range(0, 1_000_000)] public int InitialStock { get; set; }
}

public sealed class StoreSettingsDraft
{
    [Required, StringLength(120, MinimumLength = 2)] public string Name { get; set; } = string.Empty;
    [Required, RegularExpression("^#[0-9a-fA-F]{6}$")] public string PrimaryColor { get; set; } = "#166534";
    [Required, RegularExpression("^#[0-9a-fA-F]{6}$")] public string SecondaryColor { get; set; } = "#f59e0b";
    [Required, RegularExpression("^[A-Z]{3}$")] public string Currency { get; set; } = "USD";
    [EmailAddress, StringLength(254)] public string? ContactEmail { get; set; }
    [StringLength(40)] public string? ContactPhone { get; set; }
}
