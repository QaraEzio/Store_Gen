namespace GrocerySaaS.ShopAdmin.Services;

public static class Phase8Endpoints
{
    private const string XlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private static DateTime DefaultFrom => DateTime.UtcNow.Date.AddDays(-30);
    private static DateTime DefaultThrough => DateTime.UtcNow.Date;

    public static void MapPhase8Endpoints(this WebApplication app)
    {
        var reports = app.MapGroup("/reports").RequireAuthorization("ShopAdminOnly");
        reports.MapGet("/sales.xlsx", async (Phase8ReportService service, string? period, DateTime? from, DateTime? through, CancellationToken ct) =>
        {
            var rows = await service.SalesAsync(period ?? "day", from ?? DefaultFrom, through ?? DefaultThrough, ct);
            var data = new List<string[]> { new[] { "Period", "Orders", "Revenue" } };
            data.AddRange(rows.Select(x => new[] { x.Period, x.Orders.ToString(), x.Revenue.ToString("0.00") }));
            return Results.File(Phase8ReportService.Excel(data), XlsxMime, "sales-report.xlsx");
        });
        reports.MapGet("/sales.pdf", async (Phase8ReportService service, string? period, DateTime? from, DateTime? through, CancellationToken ct) =>
        {
            var rows = await service.SalesAsync(period ?? "day", from ?? DefaultFrom, through ?? DefaultThrough, ct);
            return Results.File(SimplePdfReport.Create("Sales report", rows.Select(x => $"{x.Period} | {x.Orders} orders | {x.Revenue:0.00}")), "application/pdf", "sales-report.pdf");
        });
        reports.MapGet("/top-products.xlsx", async (Phase8ReportService service, DateTime? from, DateTime? through, CancellationToken ct) =>
        {
            var rows = await service.TopProductsAsync(from ?? DefaultFrom, through ?? DefaultThrough, ct);
            var data = new List<string[]> { new[] { "Product", "Quantity", "Revenue" } };
            data.AddRange(rows.Select(x => new[] { x.Product, x.Quantity.ToString(), x.Revenue.ToString("0.00") }));
            return Results.File(Phase8ReportService.Excel(data), XlsxMime, "top-products.xlsx");
        });
        reports.MapGet("/top-products.pdf", async (Phase8ReportService service, DateTime? from, DateTime? through, CancellationToken ct) =>
        {
            var rows = await service.TopProductsAsync(from ?? DefaultFrom, through ?? DefaultThrough, ct);
            return Results.File(SimplePdfReport.Create("Top products", rows.Select(x => $"{x.Product} | {x.Quantity} sold | {x.Revenue:0.00}")), "application/pdf", "top-products.pdf");
        });
        reports.MapGet("/delivery.xlsx", async (Phase8ReportService service, DateTime? from, DateTime? through, CancellationToken ct) =>
        {
            var rows = await service.DeliveryAsync(from ?? DefaultFrom, through ?? DefaultThrough, ct);
            var data = new List<string[]> { new[] { "Status", "Orders", "Average delivery hours" } };
            data.AddRange(rows.Select(x => new[] { x.Status, x.Orders.ToString(), x.AverageHours.ToString("0.0") }));
            return Results.File(Phase8ReportService.Excel(data), XlsxMime, "delivery-performance.xlsx");
        });
        reports.MapGet("/delivery.pdf", async (Phase8ReportService service, DateTime? from, DateTime? through, CancellationToken ct) =>
        {
            var rows = await service.DeliveryAsync(from ?? DefaultFrom, through ?? DefaultThrough, ct);
            return Results.File(SimplePdfReport.Create("Delivery performance", rows.Select(x => $"{x.Status} | {x.Orders} orders | average delivered time {x.AverageHours:0.0} hours")), "application/pdf", "delivery-performance.pdf");
        });
        app.MapGet("/audit", async (Phase8ReportService service, CancellationToken ct) => Results.Ok(await service.AuditAsync(ct: ct)))
            .RequireAuthorization("ShopAdminOnly");
    }
}
