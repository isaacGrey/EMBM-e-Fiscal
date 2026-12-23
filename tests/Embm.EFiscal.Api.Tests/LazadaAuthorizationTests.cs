using System.Net;
using System.Net.Http.Json;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Embm.EFiscal.Api.Modules.Connect;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed partial class IdentityTenantTests
{
    private const string LazadaCallback = "https://callback.example.test/lazada";

    [PostgresFact]
    public async Task LazadaExchangeAndRefreshKeepSellerTokensScopedAndProtected()
    {
        var first = await SeedSubscriber();
        var second = await SeedSubscriber();
        using var setupA = Browser();
        using var setupB = Browser();
        await Login(setupA, first.Email, _password);
        await Login(setupB, second.Email, _password);
        var companyA = await CreateCompany(setupA, first.Tenant, "LAZADA-A");
        var companyB = await CreateCompany(setupB, second.Tenant, "LAZADA-B");
        var a = $"/api/workspace/{first.Tenant}/companies/{companyA}/connect";
        var b = $"/api/workspace/{second.Tenant}/companies/{companyB}/connect";
        var sellerIdA = Random.Shared.NextInt64(1_000_000_000, 9_000_000_000).ToString(CultureInfo.InvariantCulture);
        var sellerIdB = Random.Shared.NextInt64(10_000_000_000, 90_000_000_000).ToString(CultureInfo.InvariantCulture);
        await Expect(setupA.GetAsync(a + "/lazada/authorization"), HttpStatusCode.NotFound);
        await ApproveIntegration(setupA, a, "lazada");
        await ApproveIntegration(setupB, b, "lazada");
        var config = new Dictionary<string, string?>
        {
            ["LazadaSandbox:Enabled"] = "true", ["LazadaSandbox:AppKey"] = "fixture-app", ["LazadaSandbox:AppSecret"] = "fixture-secret",
            ["LazadaSandbox:CallbackUri"] = LazadaCallback,
            ["LazadaSandbox:Shops:0:SubscriberId"] = first.Tenant.ToString(), ["LazadaSandbox:Shops:0:CompanyId"] = companyA.ToString(),
            ["LazadaSandbox:Shops:0:SellerId"] = sellerIdA, ["LazadaSandbox:Shops:1:SubscriberId"] = second.Tenant.ToString(),
            ["LazadaSandbox:Shops:1:CompanyId"] = companyB.ToString(), ["LazadaSandbox:Shops:1:SellerId"] = sellerIdB
        };
        var transport = new LazadaFixtureTransport(sellerIdA, sellerIdB);
        using var app = _app.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, values) => values.AddInMemoryCollection(config))
            .ConfigureServices(services => services.AddHttpClient<LazadaSandboxClient>().ConfigurePrimaryHttpMessageHandler(() => transport)));
        using var sellerA = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var sellerB = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await Login(sellerA, first.Email, _password);
        await Login(sellerB, second.Email, _password);
        Assert.True((await Json(sellerA, a + "/catalog/lazada")).GetProperty("lazadaSandboxAvailable").GetBoolean());
        var stateA = await State(sellerA, a, sellerIdA);
        var stateB = await State(sellerB, b, sellerIdB);
        var routeA = a + "/lazada/authorization/" + sellerIdA;
        var routeB = b + "/lazada/authorization/" + sellerIdB;
        await Expect(sellerA.GetAsync(b + "/lazada/authorization"), HttpStatusCode.NotFound);
        await Expect(Mutate(sellerA, routeA + "/exchange", Callback(stateB, "code-a")), HttpStatusCode.BadRequest);
        await Expect(Mutate(sellerA, routeA + "/exchange", new { callbackUrl = $"https://other.example.test/lazada?code=code-a&state={stateA}" }), HttpStatusCode.BadRequest);
        Assert.Equal(0, transport.Calls);

        await Expect(Mutate(sellerA, routeA + "/exchange", Callback(stateA, "wrong-seller")), HttpStatusCode.BadGateway);
        await Expect(Mutate(sellerA, routeA + "/exchange", Callback(stateA, "wrong-region")), HttpStatusCode.BadGateway);
        Assert.False((await Seller(sellerA, a)).GetProperty("authorized").GetBoolean());
        var exchange = await RequestJson(sellerA, routeA + "/exchange", Callback(stateA, "code-a"));
        await Expect(Mutate(sellerA, routeA + "/exchange", Callback(stateA, "code-a")), HttpStatusCode.BadGateway);
        await Expect(Mutate(sellerB, routeB + "/exchange", Callback(stateB, "code-b")), HttpStatusCode.OK);
        Assert.Single(exchange.EnumerateObject());
        var refreshed = await RequestJson(sellerA, routeA + "/refresh", new { });
        Assert.True(refreshed.GetProperty("expiresAt").GetDateTimeOffset() > exchange.GetProperty("expiresAt").GetDateTimeOffset());
        Assert.True((await Seller(sellerA, a)).GetProperty("canRefresh").GetBoolean());
        Assert.True((await Seller(sellerB, b)).GetProperty("authorized").GetBoolean());
        Assert.Empty((await Json(sellerA, a + "/connections")).GetProperty("items").EnumerateArray());

        await Db(async db =>
        {
            var links = await db.ExternalConnections.Where(row => row.ExternalAccountId == "LazadaSandbox" &&
                (row.CompanyId == companyA || row.CompanyId == companyB)).ToArrayAsync();
            Assert.Equal(2, links.Length);
            var credentials = links.Select(row => row.CredentialReference).ToArray();
            var saved = await db.ConnectionCredentials.Where(row => credentials.Contains(row.Id)).ToArrayAsync();
            Assert.Equal(2, saved.Length);
            Assert.All(saved, row =>
            {
                Assert.NotEmpty(row.ProtectedValue);
                Assert.DoesNotContain("fixture-token", row.ProtectedValue);
                Assert.DoesNotContain("fixture-refresh", row.ProtectedValue);
            });
            Assert.Equal(2, saved.Single(row => row.CompanyId == companyA).Revision);
        });
        await Expect(Mutate(sellerA, routeA + "/disconnect", new { }), HttpStatusCode.NoContent);
        Assert.False((await Seller(sellerA, a)).GetProperty("authorized").GetBoolean());
        Assert.True((await Seller(sellerB, b)).GetProperty("authorized").GetBoolean());
        await Expect(Mutate(sellerA, routeA + "/refresh", new { }), HttpStatusCode.NotFound);

        static object Callback(string state, string code) => new { callbackUrl = LazadaCallback + "?code=" + code + "&state=" + state };
        static async Task<JsonElement> Seller(HttpClient browser, string root) =>
            Assert.Single((await Json(browser, root + "/lazada/authorization")).GetProperty("sellers").EnumerateArray());
        static async Task<string> State(HttpClient browser, string root, string sellerId)
        {
            var status = await Seller(browser, root);
            Assert.Equal(sellerId, status.GetProperty("sellerId").GetString());
            Assert.DoesNotContain("fixture-token", status.GetRawText());
            using var redirect = await browser.GetAsync(root + "/lazada/authorization/" + sellerId + "/start");
            Assert.Equal(HttpStatusCode.Found, redirect.StatusCode);
            var uri = redirect.Headers.Location!;
            Assert.Equal("https://auth.lazada.com/oauth/authorize", uri.GetLeftPart(UriPartial.Path));
            var parameters = QueryHelpers.ParseQuery(uri.Query);
            Assert.Equal(LazadaCallback, parameters["redirect_uri"].ToString());
            return parameters["state"].ToString();
        }
    }

    private sealed class LazadaFixtureTransport(string sellerA, string sellerB) : HttpMessageHandler
    {
        private readonly HashSet<string> usedCodes = [];
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("auth.lazada.com", request.RequestUri!.Host);
            Assert.Empty(request.RequestUri.Query);
            var api = request.RequestUri.AbsolutePath["/rest".Length..];
            var fields = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
            var signatureBase = api + string.Concat(fields.Where(entry => entry.Key != "sign").OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .Select(entry => entry.Key + entry.Value));
            Assert.Equal(Convert.ToHexString(HMACSHA256.HashData("fixture-secret"u8, Encoding.UTF8.GetBytes(signatureBase))), fields["sign"].ToString());
            Assert.Equal("fixture-app", fields["app_key"].ToString());
            Assert.Equal("sha256", fields["sign_method"].ToString());
            if (api == "/auth/token/refresh")
            {
                Assert.Equal("fixture-refresh-" + sellerA, fields["refresh_token"].ToString());
                return Reply(new { code = 0, country = "PH", country_user_info_list = new[] { new { country = "ph", seller_id = long.Parse(sellerA, CultureInfo.InvariantCulture) } },
                    access_token = "fixture-token-refreshed", expires_in = 7200, refresh_token = "fixture-refresh-" + sellerA, refresh_expires_in = 8000 });
            }
            Assert.Equal("/auth/token/create", api);
            var code = fields["code"].ToString();
            if (!usedCodes.Add(code)) return Reply(new { code = "InvalidCode", message = "fixture-token-should-never-be-returned" });
            var seller = code is "code-b" or "wrong-seller" ? sellerB : sellerA;
            var country = code == "wrong-region" ? "MY" : "PH";
            return Reply(new { code = "0", country, country_user_info = new[] { new { country, seller_id = seller } },
                access_token = "fixture-token-" + seller, expires_in = "3600", refresh_token = "fixture-refresh-" + seller, refresh_expires_in = "8000" });
        }

        private static HttpResponseMessage Reply(object data) => new(HttpStatusCode.OK) { Content = JsonContent.Create(data) };
    }
}
