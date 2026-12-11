using System.IO.Compression;
using System.Text;
using GrocerySaaS.ShopAdmin.Services;
using Xunit;

namespace GrocerySaaS.Tests;

public sealed class Phase8ExportTests
{
    [Fact]
    public void Excel_export_is_an_openxml_workbook()
    {
        var bytes = Phase8ReportService.Excel(new[] { new[] { "Period", "Orders" }, new[] { "2026-12-01", "4" } });
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Assert.NotNull(archive.GetEntry("[Content_Types].xml"));
        Assert.NotNull(archive.GetEntry("xl/workbook.xml"));
        using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var sheet = reader.ReadToEnd();
        Assert.Contains("2026-12-01", sheet);
        Assert.Contains("Orders", sheet);
    }

    [Fact]
    public void Pdf_export_has_a_valid_pdf_signature_and_escaped_text()
    {
        var pdf = SimplePdfReport.Create("Sales (summary)", ["Shop report"]);
        var text = Encoding.ASCII.GetString(pdf);
        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("Sales \\(summary\\)", text);
        Assert.Contains("%%EOF", text);
    }
}
