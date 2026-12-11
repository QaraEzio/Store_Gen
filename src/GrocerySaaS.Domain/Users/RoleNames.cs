namespace GrocerySaaS.Domain.Users;

/// <summary>Canonical role names used by Identity and server-side authorization policies.</summary>
public static class RoleNames
{
    public const string SuperAdmin = "SuperAdmin";
    public const string ShopAdmin = "ShopAdmin";
    public const string ShopStaff = "ShopStaff";
    public const string DeliveryMan = "DeliveryMan";
    public const string Customer = "Customer";

    public static readonly IReadOnlyList<string> All =
    [SuperAdmin, ShopAdmin, ShopStaff, DeliveryMan, Customer];
}
