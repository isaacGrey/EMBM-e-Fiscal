using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Embm.EFiscal.Api.Modules.Connect;
using Embm.EFiscal.Api.Modules.Documents;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed partial class IdentityTenantTests
{
    [PostgresFact]
    public async Task ShopeeSyncKeepsBothSellersSeparateAndCreditsPartialRefundsOnlyAfterSaveAndSend()
    {
        using var setupA = await BillingBuyer();
        using var setupB = await BillingBuyer();
        var emailA = (await Json(setupA, "/api/auth/me")).GetProperty("email").GetString()!;
        var emailB = (await Json(setupB, "/api/auth/me")).GetProperty("email").GetString()!;
        var companyA = await PaidCompany(setupA, "SHOPEE-A");
        var companyB = await PaidCompany(setupB, "SHOPEE-B");
        await ApproveIntegration(setupA, ConnectPath(companyA), "shopee");
        await ApproveIntegration(setupB, ConnectPath(companyB), "shopee");
        var transport = new ShopeeFixtureTransport(ManilaToday());
        var settings = new Dictionary<string, string?> {
            ["ShopeeSandbox:Enabled"] = "true", ["ShopeeSandbox:AutoSyncMinutes"] = "1",
            ["ShopeeSandbox:PartnerId"] = "999", ["ShopeeSandbox:PartnerKey"] = "fixture-key"
        };
        Bind(0, companyA.Subscriber, companyA.Company, "101", "fixture-a");
        Bind(1, companyB.Subscriber, companyB.Company, "202", "fixture-b");
        var invoiceA = await Issue(setupA, companyA, "Shopee-101-PHORDER01");
        var invoiceB = await Issue(setupB, companyB, "Shopee-202-PHORDER01");
        using var sandbox = _app.WithWebHostBuilder(builder => builder
            .ConfigureAppConfiguration((_, values) => values.AddInMemoryCollection(settings))
            .ConfigureServices(services => services.AddHttpClient<ShopeeSandboxClient>()
                .ConfigurePrimaryHttpMessageHandler(() => transport)));
        using var sellerA = sandbox.CreateClient();
        using var sellerB = sandbox.CreateClient();
        await Login(sellerA, emailA, _password);
        await Login(sellerB, emailB, _password);
        var a = companyA.Path[..^"documents".Length] + "connect";
        var b = companyB.Path[..^"documents".Length] + "connect";
        Assert.True((await Json(sellerA, a + "/catalog/shopee")).GetProperty("shopeeSandboxAvailable").GetBoolean());
        await Expect(sellerA.GetAsync(b + "/shopee/sales"), HttpStatusCode.NotFound);
        await Expect(Mutate(sellerA, a + "/shopee/sync/202"), HttpStatusCode.NotFound);
        var originalA = await ScheduledReport(sellerA, a);
        var originalB = await ScheduledReport(sellerB, b);
        Assert.Equal("PHORDER01", originalA.GetProperty("items")[0].GetProperty("orderId").GetString());
        Assert.Equal(125.50m, originalA.GetProperty("shops")[0].GetProperty("paidOrderValue").GetDecimal());
        Assert.Equal(219.75m, originalB.GetProperty("shops")[0].GetProperty("paidOrderValue").GetDecimal());
        Assert.NotEqual(originalA.GetProperty("items")[0].GetProperty("id").GetGuid(),
            originalB.GetProperty("items")[0].GetProperty("id").GetGuid());

        transport.CancelFirst = true;
        transport.ReturnsAvailable = true;
        var worker = sandbox.Services.GetServices<IHostedService>().OfType<ShopeeSalesWorker>().Single();
        await worker.RunOnce(CancellationToken.None);
        var pendingA = Assert.Single((await ScheduledReport(sellerA, a)).GetProperty("refunds").EnumerateArray());
        var pendingB = Assert.Single((await ScheduledReport(sellerB, b)).GetProperty("refunds").EnumerateArray());
        Assert.False(pendingA.GetProperty("paid").GetBoolean());
        Assert.False(pendingB.GetProperty("paid").GetBoolean());
        var pendingPath = companyA.Path + "/shopee-refund/" + pendingA.GetProperty("sourceOrderId").GetGuid() + "/PHRETURN01";
        Assert.False((await Json(sellerA, pendingPath)).GetProperty("ready").GetBoolean());
        transport.RefundsPaid = true;
        await worker.RunOnce(CancellationToken.None);
        var manualA = RequestJson(sellerA, a + "/shopee/sync/101", new { });
        var manualB = RequestJson(sellerB, b + "/shopee/sync/202", new { });
        await Task.WhenAll(manualA, manualB, worker.RunOnce(CancellationToken.None));
        foreach (var result in await Task.WhenAll(manualA, manualB))
        {
            Assert.Equal(0, result.GetProperty("imported").GetInt32());
            Assert.Equal(1, result.GetProperty("alreadyPresent").GetInt32());
        }
        var nextA = await ScheduledReport(sellerA, a);
        Assert.Equal("CANCELLED", nextA.GetProperty("items")[0].GetProperty("status").GetString());
        Assert.Equal(originalA.GetProperty("items")[0].GetProperty("id").GetGuid(), nextA.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal(0m, nextA.GetProperty("shops")[0].GetProperty("paidOrderValue").GetDecimal());
        var nextB = await ScheduledReport(sellerB, b);
        Assert.Equal(219.75m, nextB.GetProperty("shops")[0].GetProperty("paidOrderValue").GetDecimal());
        Assert.DoesNotContain("synthetic-private-buyer", nextA.GetRawText());
        Assert.DoesNotContain("fixture-a", nextA.GetRawText());
        await Expect(sellerB.GetAsync(b + "/source-orders/" + nextA.GetProperty("items")[0].GetProperty("id").GetGuid()), HttpStatusCode.NotFound);
        var refundA = Assert.Single(nextA.GetProperty("refunds").EnumerateArray());
        var refundB = Assert.Single(nextB.GetProperty("refunds").EnumerateArray());
        Assert.Equal(20.50m, refundA.GetProperty("amount").GetDecimal());
        Assert.Equal(35.25m, refundB.GetProperty("amount").GetDecimal());
        Assert.Equal(refundA.GetProperty("returnId").GetString(), refundB.GetProperty("returnId").GetString());
        var refundPath = "/shopee-refund/" + refundA.GetProperty("sourceOrderId").GetGuid() + "/PHRETURN01";
        await Expect(sellerB.GetAsync(companyB.Path + refundPath), HttpStatusCode.NotFound);
        await Expect(sellerA.GetAsync(companyB.Path + refundPath), HttpStatusCode.NotFound);
        await Db(async db => Assert.False(await db.FiscalDocuments.AnyAsync(doc => doc.Type == "CreditMemo" &&
            (doc.CompanyId == companyA.Company || doc.CompanyId == companyB.Company))));

        await Credit(sellerA, companyA, invoiceA, refundA, "20.50");
        await Credit(sellerB, companyB, invoiceB, refundB, "35.25");
        transport.ReturnsAvailable = false;
        await worker.RunOnce(CancellationToken.None);
        Assert.Single((await ScheduledReport(sellerA, a)).GetProperty("refunds").EnumerateArray());
        Assert.Single((await ScheduledReport(sellerB, b)).GetProperty("refunds").EnumerateArray());

        async Task<Guid> Issue(HttpClient browser, DocumentFixture company, string reference)
        {
            var invoice = Input(company, "SalesInvoice", "2") with { Date = ManilaToday(), ExternalReference = reference };
            return (await CommitDocument(browser, company, "SalesInvoice", invoice,
                await DocPreview(browser, company, "SalesInvoice", invoice))).GetProperty("id").GetGuid();
        }

        async Task Credit(HttpClient browser, DocumentFixture company, Guid invoice, JsonElement refund, string amount)
        {
            var source = refund.GetProperty("sourceOrderId").GetGuid();
            var reviewPath = company.Path + $"/shopee-refund/{source}/PHRETURN01";
            var review = await Json(browser, reviewPath);
            Assert.True(review.GetProperty("ready").GetBoolean(), review.GetRawText());
            Assert.Equal(invoice, review.GetProperty("invoiceId").GetGuid());
            var refundedItem = Assert.Single(review.GetProperty("items").EnumerateArray());
            Assert.Equal("SERVICE", refundedItem.GetProperty("sku").GetString());
            Assert.Equal(1, refundedItem.GetProperty("quantity").GetInt32());
            var lines = await Json(browser, company.Path + $"/SalesInvoice/{invoice}/source-lines");
            var line = lines.GetProperty("lines")[0].GetProperty("id").GetGuid();
            var creditLine = new DocumentLineInput(company.Item, company.Unit, null, null, null, null, null, line, amount);
            var credit = Input(company, "CreditMemo") with { Date = ManilaToday(), SourceDocumentId = invoice, AdjustmentKind = "PriceAdjustment",
                AdjustmentReason = "Sandbox partial refund", ShopeeRefund = new(source, "PHRETURN01"), Lines = [creditLine] };
            await Expect(Mutate(browser, company.Path + "/CreditMemo/preview", credit with { Lines = [creditLine with { AdjustmentAmount = "1.00" }] }), HttpStatusCode.BadRequest);
            var balance = await Balance(browser, company.Subscriber);
            var preview = await DocPreview(browser, company, "CreditMemo", credit);
            Assert.Equal(balance, await Balance(browser, company.Subscriber));
            var posted = await CommitDocument(browser, company, "CreditMemo", credit, preview);
            var id = posted.GetProperty("id").GetGuid();
            Assert.Equal(balance - 1, await Balance(browser, company.Subscriber));
            await Expect(Mutate(browser, company.Path + "/CreditMemo/commit", Operation(credit, preview)), HttpStatusCode.BadRequest);
            Assert.Equal(balance - 1, await Balance(browser, company.Subscriber));
            Assert.Equal(id, (await Json(browser, reviewPath)).GetProperty("creditMemoId").GetGuid());
            var detail = await Json(browser, company.Path + "/CreditMemo/" + id);
            Assert.Equal(invoice, detail.GetProperty("document").GetProperty("sourceDocumentId").GetGuid());
            Assert.Equal("PHRETURN01", detail.GetProperty("header").GetProperty("shopeeRefund").GetProperty("returnId").GetString());
        }

        void Bind(int index, Guid subscriber, Guid company, string shop, string token)
        {
            var prefix = $"ShopeeSandbox:Shops:{index}:";
            settings[prefix + "SubscriberId"] = subscriber.ToString();
            settings[prefix + "CompanyId"] = company.ToString();
            settings[prefix + "ShopId"] = shop;
            settings[prefix + "Name"] = "Fixture shop " + index;
            settings[prefix + "AccessToken"] = token;
        }

        static async Task<JsonElement> ScheduledReport(HttpClient seller, string path)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (true)
            {
                var report = await Json(seller, path + "/shopee/sales");
                Assert.Equal(1, report.GetProperty("autoSyncMinutes").GetInt32());
                if (report.GetProperty("totalOrders").GetInt32() > 0)
                {
                    Assert.Single(report.GetProperty("items").EnumerateArray());
                    return report;
                }
                await Task.Delay(200, timeout.Token);
            }
        }
    }

    private sealed class ShopeeFixtureTransport(DateOnly date) : HttpMessageHandler
    {
        public bool CancelFirst { get; set; }
        public bool ReturnsAvailable { get; set; }
        public bool RefundsPaid { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var query = QueryHelpers.ParseQuery(uri.Query);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("partner.test-stable.shopeemobile.com", uri.Host);
            Assert.Equal("999", query["partner_id"].ToString());
            Assert.Matches("^[a-f0-9]{64}$", query["sign"].ToString());
            var first = query["shop_id"].ToString() == "101";
            Assert.Equal(first ? "fixture-a" : "fixture-b", query["access_token"].ToString());
            var time = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
            var cancelled = first && CancelFirst;
            var status = cancelled ? "CANCELLED" : "COMPLETED";
            const string id = "PHORDER01";
            object payload = uri.AbsolutePath switch
            {
                "/api/v2/shop/get_shop_info" => new { error = "", region = "PH" },
                "/api/v2/order/get_order_list" when ReturnsAvailable => new { error = "", response = new { more = false, order_list = Array.Empty<object>() } },
                "/api/v2/order/get_order_list" => new { error = "", response = new { more = !query.ContainsKey("cursor"),
                    next_cursor = "next-page", order_list = new[] { new { order_sn = id } } } },
                "/api/v2/returns/get_return_list" => new { error = "", response = new { more = ReturnsAvailable && query["page_no"].ToString() == "0",
                    @return = ReturnsAvailable ? new[] { new { return_sn = "PHRETURN01", order_sn = id } } : [] } },
                "/api/v2/returns/get_return_detail" when query["return_sn"].ToString() == "PHRETURN01" => new { error = "",
                    response = new { return_sn = "PHRETURN01", order_sn = id, currency = "PHP", status = RefundsPaid ? "REFUND_PAID" : "PROCESSING",
                        update_time = time + (RefundsPaid ? 3 : 2), refund_amount = first ? 20.50m : 35.25m,
                        item = new[] { new { item_sku = "SERVICE", amount = 1, refund_amount = first ? 20.50m : 35.25m } } } },
                "/api/v2/order/get_order_detail" when query["order_sn_list"].ToString() == id => new { error = "",
                    response = new { order_list = new[] { new { order_sn = id, region = "PH", currency = "PHP", order_status = status,
                        create_time = time, update_time = time + (cancelled ? 2 : 1), pay_time = time + 1,
                        total_amount = first ? 125.50m : 219.75m, buyer_username = "synthetic-private-buyer" } } } },
                _ => throw new InvalidOperationException("Unexpected Shopee operation")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(payload) });
        }
    }
}
