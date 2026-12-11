using System.Globalization;
using System.Text;
using GrocerySaaS.Application.Payments;

namespace GrocerySaaS.Infrastructure.Payments;

/// <summary>Small self-contained PDF writer for portable one/multi-page invoices (built-in Helvetica font).</summary>
public sealed class InvoicePdfGenerator
{
    public byte[] Generate(InvoiceDocument invoice)
    {
        var lines = new List<string>
        {
            invoice.StoreName,
            Clean(invoice.StoreEmail) + (string.IsNullOrWhiteSpace(invoice.StorePhone) ? "" : "  |  " + Clean(invoice.StorePhone)),
            "INVOICE " + invoice.InvoiceNumber,
            "Invoice date (UTC): " + invoice.InvoiceDateUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            "Payment: " + Clean(invoice.PaymentMethod) + " / " + Clean(invoice.PaymentStatus),
            "BILL TO: " + Clean(invoice.CustomerName) + "  <" + Clean(invoice.CustomerEmail) + ">",
            "Deliver to: " + Clean(invoice.RecipientName) + "  |  " + Clean(invoice.RecipientPhone),
            Clean(invoice.AddressLine1) + (string.IsNullOrWhiteSpace(invoice.AddressLine2) ? "" : ", " + Clean(invoice.AddressLine2)),
            string.Join(", ", new[] { invoice.City, invoice.Region, invoice.PostalCode, invoice.Country }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(Clean)),
            "Delivery area: " + Clean(invoice.DeliveryAreaName),
            "--------------------------------------------------------------------------",
            "ITEM                                      QTY       UNIT PRICE        TOTAL",
            "--------------------------------------------------------------------------"
        };
        foreach (var item in invoice.Items)
            lines.Add(Clip(Clean(item.ProductName) + " · " + Clean(item.Unit), 42).PadRight(44) +
                      item.Quantity.ToString(CultureInfo.InvariantCulture).PadLeft(4) +
                      Money(item.UnitPrice, invoice.Currency).PadLeft(14) +
                      Money(item.LineTotal, invoice.Currency).PadLeft(15));
        lines.Add("--------------------------------------------------------------------------");
        lines.Add("Items subtotal: " + Money(invoice.Subtotal, invoice.Currency));
        if (invoice.DiscountAmount > 0)
            lines.Add("Coupon " + Clean(invoice.CouponCode ?? "") + " discount: -" + Money(invoice.DiscountAmount, invoice.Currency));
        lines.Add("Delivery: " + Money(invoice.DeliveryFee, invoice.Currency));
        lines.Add("TOTAL: " + Money(invoice.Total, invoice.Currency));
        lines.Add("Thank you for shopping with " + Clean(invoice.StoreName) + ".");
        var pages = lines.Chunk(48).Select(chunk => chunk.ToArray()).ToArray();
        if (pages.Length == 0) pages = [[]];
        return Compose(pages);
    }

    private static byte[] Compose(string[][] pages)
    {
        var objects = new List<byte[]>();
        void Add(string body) => objects.Add(Encoding.ASCII.GetBytes(body));
        Add("<< /Type /Catalog /Pages 2 0 R >>");
        var pageIds = Enumerable.Range(0, pages.Length).Select(i => 4 + i * 2).ToArray();
        Add("<< /Type /Pages /Kids [" + string.Join(" ", pageIds.Select(id => $"{id} 0 R")) + "] /Count " + pages.Length + " >>");
        Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        for (var i = 0; i < pages.Length; i++)
        {
            var pageId = 4 + i * 2;
            var contentId = pageId + 1;
            Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {contentId} 0 R >>");
            var stream = BuildContent(pages[i]);
            var prefix = Encoding.ASCII.GetBytes($"<< /Length {stream.Length} >>\nstream\n");
            var suffix = Encoding.ASCII.GetBytes("\nendstream");
            objects.Add(prefix.Concat(stream).Concat(suffix).ToArray());
        }
        using var output = new MemoryStream();
        var header = Encoding.ASCII.GetBytes("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");
        output.Write(header);
        var offsets = new List<long> { 0 };
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            output.Write(Encoding.ASCII.GetBytes($"{i + 1} 0 obj\n"));
            output.Write(objects[i]);
            output.Write(Encoding.ASCII.GetBytes("\nendobj\n"));
        }
        var xref = output.Position;
        output.Write(Encoding.ASCII.GetBytes($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n"));
        for (var i = 1; i < offsets.Count; i++) output.Write(Encoding.ASCII.GetBytes($"{offsets[i]:D10} 00000 n \n"));
        output.Write(Encoding.ASCII.GetBytes($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF"));
        return output.ToArray();
    }

    private static byte[] BuildContent(IEnumerable<string> lines)
    {
        var builder = new StringBuilder("BT\n/F1 9 Tf\n");
        var y = 790;
        foreach (var line in lines)
        {
            var escaped = ToAscii(line).Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal);
            builder.Append("1 0 0 1 42 ").Append(y).Append(" Tm (").Append(escaped).Append(") Tj\n");
            y -= 15;
        }
        builder.Append("ET");
        return Encoding.ASCII.GetBytes(builder.ToString());
    }

    private static string Money(decimal amount, string currency) => $"{amount.ToString("N2", CultureInfo.InvariantCulture)} {currency}";
    private static string Clean(string? value) => string.IsNullOrWhiteSpace(value) ? "" : value.Trim();
    private static string Clip(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";
    private static string ToAscii(string text) => new(text.Select(c => c is >= ' ' and <= '~' ? c : '?').ToArray());
}
