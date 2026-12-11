namespace GrocerySaaS.Domain.Orders;

public static class CustomerOrderStatuses
{
    public const string Pending = "Pending";
    public const string Confirmed = "Confirmed";
    public const string Preparing = "Preparing";
    public const string ReadyForPickup = "ReadyForPickup";
    public const string PickedUp = "PickedUp";
    public const string Delivered = "Delivered";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Pending, Confirmed, Preparing, ReadyForPickup, PickedUp, Delivered, Failed, Cancelled
    };

    public static string Display(string status) => status switch
    {
        Pending => "Order placed", Confirmed => "Confirmed", Preparing => "Being prepared",
        ReadyForPickup => "Ready for pickup", PickedUp => "Picked up", Delivered => "Delivered",
        Failed => "Delivery failed", Cancelled => "Cancelled", _ => status
    };
}
