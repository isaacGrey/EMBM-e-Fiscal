using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Embm.EFiscal.Api.Modules.Connect;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed partial class IdentityTenantTests
{
    [PostgresFact]
    public async Task TikTokSellerSalesAreIsolatedDeduplicatedAndKeepRefundsOnTheirOriginalOrder()
    {
        var first = await SeedSubscriber();
        var second = await SeedSubscriber();
        using var setupA = Browser();
        using var setupB = Browser();
        await Login(setupA, first.Email, _password);
        await Login(setupB, second.Email, _password);
        var companyA = await CreateCompany(setupA, first.Tenant, "TIKTOK-A");
        var companyB = await CreateCompany(setupB, second.Tenant, "TIKTOK-B");
        await ApproveIntegration(setupA, $"/api/workspace/{first.Tenant}/companies/{companyA}/connect", "tiktok");
        await ApproveIntegration(setupB, $"/api/workspace/{second.Tenant}/companies/{companyB}/connect", "tiktok");
        var date = ManilaToday();
        var transport = new TikTokFixtureTransport(date);
        var config = new Dictionary<string, string?> {
            ["TikTokSandbox:Enabled"] = "true", ["TikTokSandbox:AutoSyncMinutes"] = "1", ["TikTokSandbox:AppKey"] = "fixture-app",
            ["TikTokSandbox:AppSecret"] = "fixture-signing-secret"
        };
        Bind(0, first.Tenant, companyA, "101", "First seller", "fixture-one");
        Bind(1, second.Tenant, companyB, "202", "Second seller", "fixture-two");
        using var sandbox = _app.WithWebHostBuilder(builder => builder
            .ConfigureAppConfiguration((_, values) => values.AddInMemoryCollection(config))
            .ConfigureServices(services => services.AddHttpClient<TikTokSandboxClient>()
                .ConfigurePrimaryHttpMessageHandler(() => transport)));
        using var sellerA = sandbox.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var sellerB = sandbox.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await Login(sellerA, first.Email, _password);
        await Login(sellerB, second.Email, _password);
        var a = $"/api/workspace/{first.Tenant}/companies/{companyA}/connect";
        var b = $"/api/workspace/{second.Tenant}/companies/{companyB}/connect";
        Assert.True((await Json(sellerA, a + "/catalog/tiktok")).GetProperty("tikTokSandboxAvailable").GetBoolean());
        await Expect(sellerA.GetAsync(b + "/tiktok/sales"), HttpStatusCode.NotFound);
        await Expect(Mutate(sellerA, a + "/tiktok/sync/202"), HttpStatusCode.NotFound);

        var worker = sandbox.Services.GetServices<IHostedService>().OfType<TikTokSalesWorker>().Single();
        var originalA = await WaitForScheduledOrder(sellerA, a);
        var originalB = await WaitForScheduledOrder(sellerB, b);
        Assert.Equal(originalA.GetProperty("orderId").GetString(), originalB.GetProperty("orderId").GetString());
        Assert.NotEqual(originalA.GetProperty("id").GetGuid(), originalB.GetProperty("id").GetGuid());
        Assert.Equal(125.50m, originalA.GetProperty("total").GetDecimal());
        Assert.Equal(370.25m, originalB.GetProperty("total").GetDecimal());

        transport.RefundAvailable = true;
        await worker.RunOnce(CancellationToken.None);
        var manual = RequestJson(sellerA, a + "/tiktok/sync/101", new { });
        await Task.WhenAll(manual, worker.RunOnce(CancellationToken.None));
        var repeated = await manual;
        Assert.Equal(0, repeated.GetProperty("imported").GetInt32());
        Assert.Equal(0, repeated.GetProperty("updated").GetInt32());
        Assert.Equal(1, repeated.GetProperty("alreadyPresent").GetInt32());
        var repeatedB = await RequestJson(sellerB, b + "/tiktok/sync/202", new { });
        Assert.Equal(0, repeatedB.GetProperty("imported").GetInt32());
        Assert.Equal(1, repeatedB.GetProperty("alreadyPresent").GetInt32());
        var report = await Json(sellerA, a + "/tiktok/sales");
        Assert.Equal(1, report.GetProperty("totalOrders").GetInt32());
        Assert.Equal(125.50m, report.GetProperty("shops")[0].GetProperty("paidOrderValue").GetDecimal());
        Assert.NotNull(report.GetProperty("shops")[0].GetProperty("lastSyncedAt").GetString());
        Assert.Equal(1, report.GetProperty("shops")[0].GetProperty("completedRefunds").GetInt32());
        var linked = report.GetProperty("items")[0];
        Assert.Equal(originalA.GetProperty("id").GetGuid(), linked.GetProperty("id").GetGuid());
        Assert.Equal("30001", linked.GetProperty("refunds")[0].GetProperty("id").GetString());
        Assert.Equal(0, (await Json(sellerB, b + "/tiktok/sales")).GetProperty("items")[0].GetProperty("refunds").GetArrayLength());
        await Expect(sellerB.GetAsync(b + "/source-orders/" + linked.GetProperty("id").GetGuid()), HttpStatusCode.NotFound);
        Assert.DoesNotContain("fixture-one", report.GetRawText());
        Assert.DoesNotContain("fixture-signing-secret", report.GetRawText());

        static async Task<JsonElement> WaitForScheduledOrder(HttpClient seller, string path)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (true)
            {
                var report = await Json(seller, path + "/tiktok/sales");
                Assert.Equal(1, report.GetProperty("autoSyncMinutes").GetInt32());
                var orders = report.GetProperty("items");
                if (orders.GetArrayLength() > 0) return Assert.Single(orders.EnumerateArray());
                await Task.Delay(200, timeout.Token);
            }
        }

        void Bind(int index, Guid subscriber, Guid company, string shop, string name, string token)
        {
            var prefix = $"TikTokSandbox:Shops:{index}:";
            config[prefix + "SubscriberId"] = subscriber.ToString();
            config[prefix + "CompanyId"] = company.ToString();
            config[prefix + "ShopId"] = shop;
            config[prefix + "Name"] = name;
            config[prefix + "AccessToken"] = token;
        }
    }

    private sealed class TikTokFixtureTransport(DateOnly today) : HttpMessageHandler
    {
        public bool RefundAvailable { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!;
            Assert.Equal("open-api.tiktokglobalshop.com", url.Host);
            var first = request.Headers.GetValues("x-tts-access-token").Single() == "fixture-one";
            var shop = first ? "101" : "202";
            var cipher = "shop-" + shop;
            var query = QueryHelpers.ParseQuery(url.Query);
            Assert.Equal("fixture-app", query["app_key"].ToString());
            Assert.Matches("^[a-f0-9]{64}$", query["sign"].ToString());
            if (url.AbsolutePath != "/authorization/202309/shops") Assert.Equal(cipher, query["shop_cipher"].ToString());
            const string original = "190012345";
            var time = new DateTimeOffset(today.ToDateTime(new TimeOnly(9, 0)), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
            var order = new { id = original, status = "COMPLETED", create_time = time, paid_time = time, update_time = time,
                payment = new { currency = "PHP", total_amount = first ? "125.50" : "370.25" } };
            object data = url.AbsolutePath switch
            {
                "/authorization/202309/shops" => new { shops = new[] { new { id = shop, region = "PH", cipher } } },
                "/order/202309/orders/search" => new { orders = RefundAvailable && first ? [] : new[] { order } },
                "/order/202309/orders" when query["ids"].ToString() == original => new { orders = new[] { order } },
                "/return_refund/202610/returns/search" => new { return_orders = RefundAvailable && first
                    ? new[] { new { order_id = original, return_id = "30001", return_type = "REFUND",
                        return_status = "RETURN_OR_REFUND_REQUEST_COMPLETE", update_time = time + 60 } } : [] },
                _ => throw new InvalidOperationException("Unexpected provider operation")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { code = 0, data }) });
        }
    }
}
