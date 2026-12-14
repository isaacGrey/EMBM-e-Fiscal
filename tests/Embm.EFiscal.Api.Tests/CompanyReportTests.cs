using System.Net;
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
            Assert.Single(payload.GetProperty("grandTotals").EnumerateArray());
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
        var exports = (await Json(owner, reports + "/audit" + period + "&q=sales-register")).GetProperty("items").EnumerateArray();
        Assert.Contains(exports, entry => entry.GetProperty("description").GetString()!.StartsWith("Exported Sales Register for "));

        var vendorPath = "/api/vendor/monitoring/activity?days=7";
        var activity = await Json(vendor, vendorPath);
        Assert.Equal(7, activity.GetArrayLength());
        Assert.True(activity[6].GetProperty("companies").GetInt64() > 0);
        await Expect(owner.GetAsync(vendorPath), HttpStatusCode.Forbidden);
    }
}
