using System.IO.Compression;
using System.Net;
using System.Xml.Linq;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed partial class IdentityTenantTests
{
    [PostgresFact]
    public async Task DashboardsAndBuilderUseScopedPostedDocuments()
    {
        using var owner = await BillingBuyer();
        using var vendor = await ConnectorVendor();
        var fixture = await PaidCompany(owner, "INSIGHTS");
        var today = ManilaToday();
        var invoice = Input(fixture, "SalesInvoice") with { Date = today };
        var committed = await CommitDocument(owner, fixture, "SalesInvoice", invoice, await DocPreview(owner, fixture, "SalesInvoice", invoice));
        var order = Input(fixture, "SalesOrder") with { Date = today };
        await CommitDocument(owner, fixture, "SalesOrder", order, await DocPreview(owner, fixture, "SalesOrder", order));
        var invoiceId = committed.GetProperty("id").GetGuid();
        var invoicePath = fixture.Path + "/SalesInvoice/" + invoiceId;
        var source = (await Json(owner, invoicePath + "/source-lines")).GetProperty("lines")[0].GetProperty("id").GetGuid();
        var memo = Input(fixture, "CreditMemo") with
        {
            Date = today, SourceDocumentId = invoiceId, AdjustmentKind = "Return", AdjustmentReason = "Fictional return",
            Lines = [new(fixture.Item, fixture.Unit, "0.25", null, null, null, null, SourceLineId: source)]
        };
        await CommitDocument(owner, fixture, "CreditMemo", memo, await DocPreview(owner, fixture, "CreditMemo", memo));
        await Expect(owner.GetAsync(invoicePath), HttpStatusCode.OK);

        var reports = fixture.Path.Replace("/documents", "/reports");
        var period = $"?from={today:yyyy-MM-dd}&through={today:yyyy-MM-dd}";
        var dashboard = await Json(owner, reports + "/dashboard" + period + "&branch=" + fixture.Branch);
        var totals = dashboard.GetProperty("totals").EnumerateArray().ToArray();
        Assert.Equal(3, totals.Length);
        Assert.Equal(112m, Assert.Single(totals, row => row.GetProperty("type").GetString() == "SalesInvoice")
            .GetProperty("total").GetDecimal());
        var revenue = Assert.Single(dashboard.GetProperty("revenue").EnumerateArray());
        Assert.Equal(100m, revenue.GetProperty("grossSales").GetDecimal());
        Assert.Equal(75m, revenue.GetProperty("netSales").GetDecimal());
        Assert.Equal(9m, revenue.GetProperty("vat").GetDecimal());
        Assert.Equal(3, dashboard.GetProperty("trend").GetArrayLength());
        Assert.Single(dashboard.GetProperty("items").EnumerateArray());
        await Expect(owner.GetAsync(reports + "/dashboard" + period + "&branch=" + Guid.NewGuid()), HttpStatusCode.NotFound);
        await Expect(vendor.GetAsync(reports + "/dashboard" + period), HttpStatusCode.Forbidden);

        var builder = reports + "/builder" + period + "&type=SalesInvoice";
        var details = await Json(owner, builder + "&columns=number,vat,total");
        var row = Assert.Single(details.GetProperty("items").EnumerateArray());
        Assert.Equal(committed.GetProperty("id").GetGuid(), row.GetProperty("id").GetGuid());
        Assert.Equal(new[] { "SI-000001", "12", "112" }, row.GetProperty("values").EnumerateArray().Select(x => x.GetString()));
        foreach (var group in new[] { "type", "date", "month", "customer", "branch" })
        {
            var summary = await Json(owner, builder + "&layout=summary&groupBy=" + group);
            var amounts = Assert.Single(summary.GetProperty("items").EnumerateArray()).GetProperty("values");
            Assert.Equal("112", amounts[amounts.GetArrayLength() - 2].GetString());
        }
        using var excel = await owner.GetAsync(builder + "&export=true");
        Assert.Equal(HttpStatusCode.OK, excel.StatusCode);
        Assert.Equal(Modules.MasterData.MasterSpreadsheet.ExcelMediaType, excel.Content.Headers.ContentType?.MediaType);
        await Expect(owner.GetAsync(builder + "&columns=number,secret"), HttpStatusCode.BadRequest);
        foreach (var report in new[] { "sales-register", "sales-summary", "sales-customer", "sales-item",
                     "order-register", "memo-register", "vat-summary", "discount-summary", "activity-register" })
        {
            var path = reports + "/accounting" + period + "&report=" + report;
            var payload = await Json(owner, path);
            Assert.NotEmpty(payload.GetProperty("items").EnumerateArray());
            var total = Assert.Single(payload.GetProperty("grandTotals").EnumerateArray());
            if (report == "sales-register")
            {
                Assert.Equal(new[] { "date", "number", "customer", "branch", "currency", "grossVatInclusive", "discount", "vat", "netSales" },
                    payload.GetProperty("columns").EnumerateArray().Select(column => column.GetProperty("key").GetString()));
                var sale = Assert.Single(payload.GetProperty("items").EnumerateArray()).GetProperty("values");
                Assert.Equal("112", sale[5].GetString());
                Assert.Equal("100", sale[8].GetString());
                Assert.Equal("100", total.GetProperty("values")[8].GetString());
            }
            else if (report == "activity-register")
            {
                var credit = Assert.Single(payload.GetProperty("items").EnumerateArray(), item => item.GetProperty("type").GetString() == "CreditMemo");
                Assert.Equal(new[] { "0", "-3", "-28", "-28" }, credit.GetProperty("values").EnumerateArray().Skip(6).Select(cell => cell.GetString()));
                Assert.Equal("84", total.GetProperty("values")[8].GetString());
            }
            await Expect(vendor.GetAsync(path + "&export=pdf"), HttpStatusCode.Forbidden);
        }
        var reportPath = reports + "/accounting" + period + "&report=sales-register";
        using var pdf = await owner.GetAsync(reportPath + "&export=pdf");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync()));
        await Expect(owner.GetAsync(reportPath + "&export=xlsx"), HttpStatusCode.OK);
        var audit = (await Json(owner, reports + "/audit" + period + "&q=SalesInvoice")).GetProperty("items").EnumerateArray();
        Assert.Contains(audit, entry => entry.GetProperty("description").GetString() == "Viewed Sales Invoice SI-000001");
        var filteredAudit = reports + "/audit" + period + "&branch=" + fixture.Branch + "&q=SalesInvoice";
        var auditRows = (await Json(owner, filteredAudit)).GetProperty("items").EnumerateArray();
        var activitySummary = (await Json(owner, filteredAudit + "&summary=true")).GetProperty("items").EnumerateArray().ToArray();
        Assert.NotEmpty(activitySummary);
        Assert.Equal(auditRows.Count(), activitySummary.Sum(row => row.GetProperty("count").GetInt32()));
        Assert.All(activitySummary, row => Assert.Equal(today.Year * 100 + today.Month, row.GetProperty("month").GetInt32()));
        await Expect(owner.GetAsync(reports + "/audit" + period + "&summary=true&branch=" + Guid.NewGuid()), HttpStatusCode.NotFound);
        await Expect(vendor.GetAsync(reports + "/audit" + period + "&summary=true"), HttpStatusCode.Forbidden);
        var exports = (await Json(owner, reports + "/audit" + period + "&q=sales-register")).GetProperty("items").EnumerateArray();
        Assert.Contains(exports, entry => entry.GetProperty("description").GetString()!.StartsWith("Exported Sales Register for "));

        var discounted = invoice with
        {
            Lines = [invoice.Lines![0] with { UnitPrice = "112", VatPricing = "Inclusive", ManualDiscount = new("Percentage", "10") },
                invoice.Lines[0] with { UnitPrice = "100", VatPricing = "Exclusive", ManualDiscount = new("Fixed", "15") }]
        };
        var discountedInvoice = await CommitDocument(owner, fixture, "SalesInvoice", discounted, await DocPreview(owner, fixture, "SalesInvoice", discounted));
        var register = await Json(owner, reportPath);
        var discountedRow = Assert.Single(register.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == discountedInvoice.GetProperty("id").GetGuid());
        Assert.Equal(new[] { "224", "26.2", "21", "175" }, discountedRow.GetProperty("values").EnumerateArray().Skip(5).Select(x => x.GetString()));
        Assert.Equal("336", register.GetProperty("grandTotals")[0].GetProperty("values")[5].GetString());

        var detailPath = reports + "/accounting" + period + "&report=activity-register";
        using var adjustmentExcel = await owner.GetAsync(detailPath + "&export=xlsx");
        Assert.Equal(HttpStatusCode.OK, adjustmentExcel.StatusCode);
        using var workbook = new ZipArchive(await adjustmentExcel.Content.ReadAsStreamAsync());
        XNamespace sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var cells = XDocument.Load(workbook.GetEntry("xl/worksheets/sheet1.xml")!.Open()).Descendants(sheet + "c");
        Assert.Contains(cells, cell => (string?)cell.Attribute("s") == "2" && (string?)cell.Element(sheet + "v") == "-28");
        var styles = XDocument.Load(workbook.GetEntry("xl/styles.xml")!.Open());
        Assert.Equal("39", (string?)styles.Root!.Element(sheet + "cellXfs")!.Elements().ElementAt(2).Attribute("numFmtId"));

        var vendorPath = "/api/vendor/monitoring/activity?days=7";
        var activity = await Json(vendor, vendorPath);
        Assert.Equal(7, activity.GetArrayLength());
        Assert.True(activity[6].GetProperty("companies").GetInt64() > 0);
        await Expect(owner.GetAsync(vendorPath), HttpStatusCode.Forbidden);
    }
}
