using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Embm.EFiscal.Api.Modules.Connect;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed partial class IdentityTenantTests
{
    [PostgresFact]
    public async Task ShopeeAutomaticallyImportsIsolatedOrdersAndReplaysUpdatesWithoutDuplicates()
    {
        var first = await SeedSubscriber();
        var second = await SeedSubscriber();
        using var setupA = Browser();
        using var setupB = Browser();
        await Login(setupA, first.Email, _password);
        await Login(setupB, second.Email, _password);
        var companyA = await CreateCompany(setupA, first.Tenant, "SHOPEE-A");
        var companyB = await CreateCompany(setupB, second.Tenant, "SHOPEE-B");
        var transport = new ShopeeFixtureTransport(ManilaToday());
        var settings = new Dictionary<string, string?> {
            ["ShopeeSandbox:Enabled"] = "true", ["ShopeeSandbox:AutoSyncMinutes"] = "1",
            ["ShopeeSandbox:PartnerId"] = "999", ["ShopeeSandbox:PartnerKey"] = "fixture-key"
        };
        Bind(0, first.Tenant, companyA, "101", "fixture-a");
        Bind(1, second.Tenant, companyB, "202", "fixture-b");
        using var sandbox = _app.WithWebHostBuilder(builder => builder
            .ConfigureAppConfiguration((_, values) => values.AddInMemoryCollection(settings))
            .ConfigureServices(services => services.AddHttpClient<ShopeeSandboxClient>()
                .ConfigurePrimaryHttpMessageHandler(() => transport)));
        using var sellerA = sandbox.CreateClient();
        using var sellerB = sandbox.CreateClient();
        await Login(sellerA, first.Email, _password);
        await Login(sellerB, second.Email, _password);
        var a = $"/api/workspace/{first.Tenant}/companies/{companyA}/connect";
        var b = $"/api/workspace/{second.Tenant}/companies/{companyB}/connect";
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
        var worker = sandbox.Services.GetServices<IHostedService>().OfType<ShopeeSalesWorker>().Single();
        await worker.RunOnce(CancellationToken.None);
        var manual = RequestJson(sellerA, a + "/shopee/sync/101", new { });
        await Task.WhenAll(manual, worker.RunOnce(CancellationToken.None));
        Assert.Equal(0, (await manual).GetProperty("imported").GetInt32());
        Assert.Equal(1, (await manual).GetProperty("alreadyPresent").GetInt32());
        var nextA = await ScheduledReport(sellerA, a);
        Assert.Equal("CANCELLED", nextA.GetProperty("items")[0].GetProperty("status").GetString());
        Assert.Equal(originalA.GetProperty("items")[0].GetProperty("id").GetGuid(), nextA.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Equal(0m, nextA.GetProperty("shops")[0].GetProperty("paidOrderValue").GetDecimal());
        var nextB = await ScheduledReport(sellerB, b);
        Assert.Equal(219.75m, nextB.GetProperty("shops")[0].GetProperty("paidOrderValue").GetDecimal());
        Assert.DoesNotContain("synthetic-private-buyer", nextA.GetRawText());
        Assert.DoesNotContain("fixture-a", nextA.GetRawText());
        await Expect(sellerB.GetAsync(b + "/source-orders/" + nextA.GetProperty("items")[0].GetProperty("id").GetGuid()), HttpStatusCode.NotFound);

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
                "/api/v2/order/get_order_list" => new { error = "", response = new { more = !query.ContainsKey("cursor"),
                    next_cursor = "next-page", order_list = new[] { new { order_sn = id } } } },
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
