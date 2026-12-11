using System.Globalization;

namespace GrocerySaaS.Storefront;

public static class StorefrontFormatting
{
    public static string Money(decimal amount, string? currency)
    {
        var code = string.IsNullOrWhiteSpace(currency) ? "USD" : currency.ToUpperInvariant();
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.NumberFormat.CurrencySymbol = code switch
        {
            "USD" => "$", "EUR" => "€", "GBP" => "£", "CAD" => "CA$", "AUD" => "A$", "MMK" => "Ks ", _ => code + " "
        };
        return amount.ToString("C", culture);
    }
}
