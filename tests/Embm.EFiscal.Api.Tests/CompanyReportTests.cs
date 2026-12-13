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

        var reports = fixture.Path.Replace("/documents", "/reports");
        var period = $"?from={today:yyyy-MM-dd}&through={today:yyyy-MM-dd}";
        var dashboard = await Json(owner, reports + "/dashboard" + period + "&branch=" + fixture.Branch);
        var totals = dashboard.GetProperty("totals").EnumerateArray().ToArray();
        Assert.Equal(2, totals.Length);
        Assert.Equal(112m, Assert.Single(totals, row => row.GetProperty("type").GetString() == "SalesInvoice")
            .GetProperty("total").GetDecimal());
        Assert.NotEmpty(dashboard.GetProperty("activity").EnumerateArray());
        Assert.Equal(2, dashboard.GetProperty("trend").GetArrayLength());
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

        var vendorPath = "/api/vendor/monitoring/activity?days=7";
        var activity = await Json(vendor, vendorPath);
        Assert.Equal(7, activity.GetArrayLength());
        Assert.True(activity[6].GetProperty("companies").GetInt64() > 0);
        await Expect(owner.GetAsync(vendorPath), HttpStatusCode.Forbidden);
    }
}
