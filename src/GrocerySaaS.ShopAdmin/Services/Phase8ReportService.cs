using System.IO.Compression;
using System.Text;
using System.Xml;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Auditing;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.ShopAdmin.Services;

public sealed record SalesReportRow(string Period, int Orders, decimal Revenue);
public sealed record TopProductRow(string Product, int Quantity, decimal Revenue);
public sealed record DeliveryReportRow(string Status, int Orders, decimal AverageHours);

/// <summary>All report and audit queries are explicitly constrained to the active shop.</summary>
public sealed class Phase8ReportService(GroceryDbContext db, ITenantContext tenant)
{
    private Guid TenantId => tenant.TenantId ?? throw new InvalidOperationException("A shop tenant is required.");

    public async Task<IReadOnlyList<SalesReportRow>> SalesAsync(string period, DateTime from, DateTime through, CancellationToken ct = default)
    {
        var tenantId = TenantId;
        var start = new DateTimeOffset(DateTime.SpecifyKind(from.Date, DateTimeKind.Utc));
        var end = new DateTimeOffset(DateTime.SpecifyKind(through.Date.AddDays(1), DateTimeKind.Utc));
        var orders = await db.CustomerOrders.AsNoTracking().Where(o => o.TenantId == tenantId && o.CreatedAtUtc >= start && o.CreatedAtUtc < end)
            .Select(o => new { o.CreatedAtUtc, o.Total }).ToListAsync(ct);
        Func<DateTimeOffset, DateTime> key = period.ToLowerInvariant() switch
        {
            "week" => d => d.UtcDateTime.Date.AddDays(-(((int)d.UtcDateTime.DayOfWeek + 6) % 7)),
            "month" => d => new DateTime(d.UtcDateTime.Year, d.UtcDateTime.Month, 1),
            _ => d => d.UtcDateTime.Date
        };
        return orders.GroupBy(o => key(o.CreatedAtUtc)).OrderBy(g => g.Key)
            .Select(g => new SalesReportRow(g.Key.ToString("yyyy-MM-dd"), g.Count(), g.Sum(x => x.Total))).ToArray();
    }

    public async Task<IReadOnlyList<TopProductRow>> TopProductsAsync(DateTime from, DateTime through, CancellationToken ct = default)
    {
        var tenantId = TenantId;
        var start = new DateTimeOffset(DateTime.SpecifyKind(from.Date, DateTimeKind.Utc));
        var end = new DateTimeOffset(DateTime.SpecifyKind(through.Date.AddDays(1), DateTimeKind.Utc));
        return await db.CustomerOrderItems.AsNoTracking().Where(i => i.TenantId == tenantId && i.Order.CreatedAtUtc >= start && i.Order.CreatedAtUtc < end)
            .GroupBy(i => i.ProductName).Select(g => new TopProductRow(g.Key, g.Sum(i => i.Quantity), g.Sum(i => i.LineTotal)))
            .OrderByDescending(x => x.Quantity).Take(20).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<DeliveryReportRow>> DeliveryAsync(DateTime from, DateTime through, CancellationToken ct = default)
    {
        var tenantId = TenantId;
        var start = new DateTimeOffset(DateTime.SpecifyKind(from.Date, DateTimeKind.Utc));
        var end = new DateTimeOffset(DateTime.SpecifyKind(through.Date.AddDays(1), DateTimeKind.Utc));
        var orders = await db.CustomerOrders.AsNoTracking().Where(o => o.TenantId == tenantId && o.CreatedAtUtc >= start && o.CreatedAtUtc < end)
            .Select(o => new { o.Status, o.CreatedAtUtc, DeliveredAt = o.StatusHistory.Where(h => h.Status == "Delivered").Select(h => (DateTimeOffset?)h.CreatedAtUtc).Min() })
            .ToListAsync(ct);
        return orders.GroupBy(o => o.Status).Select(g => new DeliveryReportRow(g.Key, g.Count(),
            (decimal)g.Where(x => x.DeliveredAt.HasValue).Select(x => (x.DeliveredAt!.Value - x.CreatedAtUtc).TotalHours).DefaultIfEmpty(0d).Average())).ToArray();
    }

    public Task<List<AuditLogEntry>> AuditAsync(int take = 200, CancellationToken ct = default)
    {
        var tenantId = TenantId;
        return db.AuditLogEntries.AsNoTracking().Where(x => x.TenantId == tenantId).OrderByDescending(x => x.CreatedAtUtc).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
    }

    public static byte[] Excel(IEnumerable<string[]> rows)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, true))
        {
            Add(archive, "[Content_Types].xml", "<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
            Add(archive, "_rels/.rels", "<?xml version=\"1.0\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Add(archive, "xl/workbook.xml", "<?xml version=\"1.0\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Report\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Add(archive, "xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            var sheet = new StringBuilder("<?xml version=\"1.0\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
            var r = 0;
            foreach (var row in rows) { r++; sheet.Append($"<row r=\"{r}\">"); for (var c = 0; c < row.Length; c++) { var col = (char)('A' + c); sheet.Append($"<c r=\"{col}{r}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{XmlEscape(row[c])}</t></is></c>"); } sheet.Append("</row>"); }
            sheet.Append("</sheetData></worksheet>"); Add(archive, "xl/worksheets/sheet1.xml", sheet.ToString());
        }
        return memory.ToArray();
    }
    private static string XmlEscape(string value) => System.Security.SecurityElement.Escape(value) ?? string.Empty;
    private static void Add(ZipArchive zip, string path, string content) { using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false)); writer.Write(content); }
}
