using System.ComponentModel.DataAnnotations;

namespace GrocerySaaS.Application.Storefront;

public sealed record StorefrontBrand(string Name, string Subdomain, string PrimaryColor,
    string SecondaryColor, string Currency, string? LogoPath, string? ContactPhone);
public sealed record StoreCategory(Guid Id, string Name, string? ImagePath, int ProductCount);
public sealed record StoreProduct(Guid Id, string Name, string Description, string Sku, decimal Price,
    decimal? DiscountPrice, string Unit, int StockQuantity, string? ImagePath, Guid? CategoryId,
    string? CategoryName, DateTimeOffset CreatedAtUtc)
{
    public decimal CurrentPrice => DiscountPrice ?? Price;
    public bool IsAvailable => StockQuantity > 0;
}
public sealed record CartLine(Guid ProductId, string ProductName, string? ImagePath, string Unit,
    decimal UnitPrice, int Quantity, int StockQuantity)
{
    public decimal LineTotal => UnitPrice * Quantity;
}
public sealed record ShoppingCart(IReadOnlyList<CartLine> Items, decimal Subtotal, int ItemCount)
{
    public static ShoppingCart Empty { get; } = new(Array.Empty<CartLine>(), 0m, 0);
}
public sealed class AddressDraft
{
    public Guid? Id { get; set; }
    [Required, StringLength(40, MinimumLength = 2)] public string Label { get; set; } = "Home";
    [Required, StringLength(160, MinimumLength = 2)] public string RecipientName { get; set; } = string.Empty;
    [Required, StringLength(40, MinimumLength = 7)] public string PhoneNumber { get; set; } = string.Empty;
    [Required, StringLength(200, MinimumLength = 5)] public string AddressLine1 { get; set; } = string.Empty;
    [StringLength(200)] public string? AddressLine2 { get; set; }
    [Required, StringLength(100)] public string City { get; set; } = string.Empty;
    [StringLength(100)] public string? Region { get; set; }
    [StringLength(24)] public string? PostalCode { get; set; }
    [Required, StringLength(100)] public string Country { get; set; } = string.Empty;
    [Required] public Guid DeliveryAreaId { get; set; }
    public bool IsDefault { get; set; }
}
public sealed record CustomerAddressView(Guid Id, string Label, string RecipientName, string PhoneNumber,
    string AddressLine1, string? AddressLine2, string City, string? Region, string? PostalCode,
    string Country, Guid DeliveryAreaId, string DeliveryAreaName, decimal DeliveryFee,
    decimal MinimumOrderAmount, bool IsDefault);
public sealed record DeliveryAreaChoice(Guid Id, string Name, decimal DeliveryFee, decimal MinimumOrderAmount);
public sealed record OrderLineView(string ProductName, string Unit, decimal UnitPrice, int Quantity, decimal LineTotal);
public sealed record OrderReceipt(Guid Id, string OrderNumber, string Status, string PaymentMethod,
    int ItemCount, decimal Subtotal, decimal DeliveryFee, decimal Total, DateTimeOffset CreatedAtUtc,
    string RecipientName, string PhoneNumber, string AddressLine1, string? AddressLine2, string City,
    string? Region, string? PostalCode, string Country, string DeliveryAreaName,
    IReadOnlyList<OrderLineView> Items, decimal DiscountAmount = 0m, string? CouponCode = null,
    string PaymentStatus = "Pending");
public sealed record CustomerOrderHistoryEntry(string Status, string EventType, string ActorName,
    string? Note, DateTimeOffset CreatedAtUtc);
public sealed record CustomerOrderTracking(OrderReceipt Receipt, IReadOnlyList<CustomerOrderHistoryEntry> Timeline);
