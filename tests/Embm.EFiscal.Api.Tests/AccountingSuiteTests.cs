using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Embm.EFiscal.AccountingSuite;
using Embm.EFiscal.Api.Modules.Connect;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed class AccountingSuiteTests
{
    [Fact]
    public void DraftUsesTheCommittedFivePercentItemDiscountAndSeparateVat()
    {
        var invoice = Invoice();
        var draft = AccountingSuiteInvoice.Draft(invoice);
        Assert.NotNull(draft);
        var json = JsonSerializer.SerializeToElement(draft, SpecImport.Json);
        var header = json.GetProperty("header");
        var line = json.GetProperty("lines")[0].GetProperty("values");

        var sourceReference = invoice.Id.ToString("N");
        Assert.Equal(sourceReference[..20], header.GetProperty("RefNum").GetString());
        Assert.Equal($"EMBM eFiscal:{sourceReference}", header.GetProperty("Memo").GetString());
        Assert.True(header.GetProperty("DiscountLineItems").GetBoolean());
        Assert.False(header.TryGetProperty("DiscountPercent", out _));
        Assert.Equal("Percent", line.GetProperty("DiscountType").GetString());
        Assert.Equal(5m, line.GetProperty("DiscountPercent").GetDecimal());
        Assert.Equal(5m, line.GetProperty("Discount").GetDecimal());
        Assert.Equal(95m, line.GetProperty("LineTotal").GetDecimal());
        Assert.Equal(11.40m, header.GetProperty("VATTotal").GetDecimal());
        Assert.Equal(106.40m, header.GetProperty("DocumentTotal").GetDecimal());
    }

    [Theory]
    [InlineData("CreditMemo")]
    [InlineData("SalesOrder")]
    public void UnsupportedDocumentTypesHaveNoProviderDraft(string type)
    {
        var invoice = Invoice();
        invoice.Type = type;
        Assert.Null(AccountingSuiteInvoice.Draft(invoice));
    }

    [Fact]
    public void UnverifiedTaxAndDiscountTreatmentsHaveNoProviderDraft()
    {
        var invoice = Invoice();
        invoice.IncomeWithholding = 1;
        Assert.Null(AccountingSuiteInvoice.Draft(invoice));
        invoice = Invoice();
        invoice.Lines[0].CommercialDiscount = 4;
        Assert.Null(AccountingSuiteInvoice.Draft(invoice));
        invoice = Invoice();
        invoice.Lines[0].Terms = ConnectorRules.Freeze(new { classification = "VATable", inclusive = true });
        Assert.Null(AccountingSuiteInvoice.Draft(invoice));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CreditReadbackRequiresTheOriginalOrderLineForEachLinkedInvoiceLine(bool fromOrder)
    {
        var credit = Invoice();
        credit.Type = "CreditMemo";
        credit.SourceDocumentId = Guid.NewGuid();
        var originalInvoice = Guid.NewGuid();
        var originalLine = Guid.NewGuid();
        var order = Guid.NewGuid();
        var orderLine = Guid.NewGuid();
        var classId = Guid.NewGuid();
        var providerClass = Guid.NewGuid();
        credit.Snapshot = new FiscalDocumentSnapshot
        {
            Header = ConnectorRules.Freeze(new { adjustmentKind = "Return", @class = new DocumentClass(classId, "QA", "Test Class", 1) })
        };
        var keys = Enumerable.Range(0, 12).Select(_ => Guid.NewGuid()).ToArray();
        var refs = new SuiteInvoiceReferences(keys[0], keys[1], keys[2], keys[3], keys[4], keys[5], keys[6], keys[7],
            keys[8], keys[9], keys[10], keys[11], providerClass, providerClass);
        var mapping = new SuiteInvoiceMapping(credit.CustomerId, credit.Lines[0].ItemId, credit.Lines[0].UnitId, credit.BranchId, refs, classId);
        var links = new Dictionary<Guid, Guid> { [credit.Lines[0].Id] = originalLine };
        JsonElement SourceReadback(Guid sourceOrderLine) => JsonSerializer.SerializeToElement(new
        {
            Class_Key = providerClass,
            LineItems = new[] { new { LineID = originalLine, Class_Key = providerClass, Order_Key = order, OrderLineID = sourceOrderLine } }
        });

        var source = AccountingSuiteJobs.CreditSource(originalInvoice, links, SourceReadback(orderLine), fromOrder);
        Assert.NotNull(source);
        var payload = AccountingSuiteInvoice.ProviderPayload(credit, mapping, source);
        Assert.True(payload.HasValue);
        Assert.Equal(originalInvoice, payload.Value.GetProperty("ParentDocument").GetGuid());
        Assert.Equal(providerClass, payload.Value.GetProperty("Class_Key").GetGuid());
        var line = payload.Value.GetProperty("LineItems")[0];
        Assert.Equal(originalInvoice, line.GetProperty("Invoice_Key").GetGuid());
        Assert.Equal(originalLine, line.GetProperty("InvoiceLineID").GetGuid());
        Assert.Equal(providerClass, line.GetProperty("Class_Key").GetGuid());
        if (fromOrder)
        {
            Assert.Equal(order, line.GetProperty("Order_Key").GetGuid());
            Assert.Equal(orderLine, line.GetProperty("OrderLineID").GetGuid());
            Assert.False(SuiteReadback.FieldMatches("OrderLineID", line.GetProperty("OrderLineID"), JsonSerializer.SerializeToElement(Guid.NewGuid())));
            Assert.Null(AccountingSuiteJobs.CreditSource(originalInvoice, links, SourceReadback(Guid.Empty), true));
        }
        else
        {
            Assert.False(line.TryGetProperty("Order_Key", out _));
            Assert.False(line.TryGetProperty("OrderLineID", out _));
        }
    }

    [Fact]
    public async Task BothDevelopmentRoutesRequireAuthentication()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host.UseEnvironment("Development"));
        using var client = factory.CreateClient();
        var path = $"/api/workspace/{Guid.NewGuid()}/companies/{Guid.NewGuid()}/connect/accountingsuite";
        using var contract = await client.GetAsync(path + "/contract");
        using var preview = await client.GetAsync(path + $"/sales-invoices/{Guid.NewGuid()}/preview");
        Assert.Equal(HttpStatusCode.Unauthorized, contract.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, preview.StatusCode);
    }

    private static FiscalDocument Invoice() => new()
    {
        Type = "SalesInvoice", ExchangeRate = 1, GrossSales = 100, CommercialDiscount = 5,
        VatableSales = 95, Vat = 11.40m, Total = 106.40m, AmountDue = 106.40m,
        Lines =
        [
            new FiscalDocumentLine
            {
                Position = 1, Description = "Synthetic service", Quantity = 1, UnitPrice = 100, BaseFactor = 1,
                Gross = 100, CommercialDiscount = 5, VatableSales = 95, Vat = 11.40m, Total = 106.40m,
                Terms = ConnectorRules.Freeze(new
                {
                    classification = "VATable", inclusive = false,
                    discounts = new[] { new { scope = "Line", rule = new { terms = new { category = "Commercial", method = "Percentage", amount = "5" } } } }
                })
            }
        ]
    };
}

public sealed partial class IdentityTenantTests
{
    [PostgresFact]
    public async Task AccountingSuiteBridgeProofBindsOneResourceAndRejectsReplayAndRevocation()
    {
        using var owner = await BillingBuyer();
        var company = await PaidCompany(owner, "ACS-AGENT");
        var sibling = await CreateCompany(owner, company.Subscriber, "ACS-AGENT-SIBLING");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var wrongKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var registrationPath = ConnectPath(company) + "/bridge/registrations";
        await ApproveIntegration(owner, ConnectPath(company), "accountingsuite");
        using var registered = await Mutate(owner, registrationPath, new
        {
            publicKeyFingerprint = BridgeProtocol.Fingerprint(key.ExportSubjectPublicKeyInfo()),
            agentVersion = BridgeProtocol.AgentVersion,
            installedAdapters = new[] { new { code = "accountingsuite", version = BridgeProtocol.AdapterVersion } }
        });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        using var entry = JsonDocument.Parse(await registered.Content.ReadAsStringAsync());
        var id = entry.RootElement.GetProperty("id").GetGuid();
        using var agent = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var transport = $"{BridgeProtocol.Route}/{id:D}";
        var bind = $"{registrationPath}/{id:D}/bind-resource";
        var resource = new BridgeResource(Guid.NewGuid(), new string('A', 64));
        var changed = resource with { Schema = new string('B', 64) };
        BridgeMessage Message(string operation, long sequence, BridgeResource? observation = null) =>
            new(id, operation, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), sequence,
                BridgeProtocol.AgentVersion, BridgeProtocol.AdapterVersion, null, null, observation);
        Task<HttpResponseMessage> Send(string route, BridgeMessage message, ECDsa signer) =>
            agent.PostAsJsonAsync(transport + route, BridgeProtocol.Sign(signer, message));
        async Task<string?> Status()
        {
            var view = await Json(owner, registrationPath);
            return view.GetProperty("items").EnumerateArray().Single().GetProperty("status").GetString();
        }

        await Expect(Send("/heartbeat", Message(BridgeProtocol.Heartbeat, 1, resource), key), HttpStatusCode.Unauthorized);
        using var challenge = await agent.PostAsync(transport + "/challenge", null);
        Assert.Equal(HttpStatusCode.OK, challenge.StatusCode);
        var token = (await challenge.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("challenge").GetString();
        var enrollment = Message(BridgeProtocol.Enroll, 1) with
        {
            Challenge = token, PublicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())
        };
        await Expect(Send("/enroll", enrollment, wrongKey), HttpStatusCode.Unauthorized);
        await Expect(Send("/enroll", enrollment, key), HttpStatusCode.OK);
        await Expect(Send("/enroll", enrollment, key), HttpStatusCode.Unauthorized);
        await Expect(Mutate(owner, bind, resource), HttpStatusCode.Conflict);
        await Expect(Send("/heartbeat", Message(BridgeProtocol.Heartbeat, 2, resource) with { Timestamp = 0 }, key),
            HttpStatusCode.Unauthorized);
        var heartbeat = Message(BridgeProtocol.Heartbeat, 2, resource);
        var attempts = await Task.WhenAll(Send("/heartbeat", heartbeat, key), Send("/heartbeat", heartbeat, key));
        Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.Unauthorized);
        foreach (var result in attempts) result.Dispose();
        Assert.Equal("Awaiting Binding", await Status());
        var foreignBind = $"/api/workspace/{company.Subscriber}/companies/{sibling}/connect/bridge/registrations/{id:D}/bind-resource";
        await Expect(Mutate(owner, foreignBind, resource), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, bind, changed), HttpStatusCode.Conflict);
        await Expect(Mutate(owner, bind, resource), HttpStatusCode.OK);
        Assert.Equal("Bound Read Only", await Status());
        await Expect(Send("/heartbeat", Message(BridgeProtocol.Heartbeat, 3, changed), key), HttpStatusCode.OK);
        Assert.Equal("Resource Changed", await Status());
        await Expect(Mutate(owner, bind, changed), HttpStatusCode.Conflict);
        await Expect(Mutate(owner, $"{registrationPath}/{id:D}/revoke"), HttpStatusCode.OK);
        await Expect(Send("/heartbeat", Message(BridgeProtocol.Heartbeat, 4, resource), key), HttpStatusCode.Unauthorized);
        Assert.Equal("Revoked", await Status());
    }

    [PostgresFact]
    public async Task AccountingSuitePostsThroughOneUsePermitsAndVerifiesAnUncertainResult()
    {
        using var owner = await BillingBuyer();
        var company = await PaidCompany(owner, "ACS-WRITE");
        var connect = ConnectPath(company);
        var registrations = connect + "/bridge/registrations";
        await ApproveIntegration(owner, connect, "accountingsuite");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = key.ExportSubjectPublicKeyInfo();
        using var registered = await Mutate(owner, registrations, new
        {
            publicKeyFingerprint = BridgeProtocol.Fingerprint(publicKey),
            agentVersion = BridgeProtocol.AgentVersion,
            installedAdapters = new[] { new { code = "accountingsuite", version = BridgeProtocol.AdapterVersion } }
        });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        var id = (await registered.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var agent = _app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var path = $"{BridgeProtocol.Route}/{id:D}/";
        var sequence = 0L;
        BridgeMessage Message(string operation) => new(id, operation, DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ++sequence, BridgeProtocol.AgentVersion, BridgeProtocol.AdapterVersion, null, null, null);
        Task<HttpResponseMessage> Send(string route, BridgeMessage message) =>
            agent.PostAsJsonAsync(path + route, BridgeProtocol.Sign(key, message));
        async Task<SuiteTask> Claim(string stage)
        {
            using var response = await Send("claim", Message(BridgeProtocol.Claim));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var task = await response.Content.ReadFromJsonAsync<SuiteTask>(BridgeProtocol.Json);
            Assert.NotNull(task);
            Assert.Equal(stage, task.Stage);
            return task;
        }
        Task<HttpResponseMessage> Permit(SuiteTask task, string step) => Send("permit",
            Message(BridgeProtocol.Permit) with { Action = new SuiteAction(task.Id, task.Lease, step) });
        Task<HttpResponseMessage> Report(SuiteTask task, SuiteObservation observation) => Send("result",
            Message(BridgeProtocol.Result) with { Action = new SuiteAction(task.Id, task.Lease, "Readback", observation) });

        using var challenge = await agent.PostAsync(path + "challenge", null);
        challenge.EnsureSuccessStatusCode();
        var token = (await challenge.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("challenge").GetString();
        await Expect(Send("enroll", Message(BridgeProtocol.Enroll) with { Challenge = token, PublicKey = Convert.ToBase64String(publicKey) }), HttpStatusCode.OK);
        var keys = Enumerable.Range(0, 14).Select(_ => Guid.NewGuid()).ToArray();
        var references = new SuiteInvoiceReferences(keys[0], keys[1], keys[2], keys[3], keys[4], keys[5], keys[6], keys[7],
            keys[8], keys[9], keys[10], keys[11], keys[12], keys[13]);
        var resource = new BridgeResource(Guid.NewGuid(), new string('A', 64));
        await Expect(Send("heartbeat", Message(BridgeProtocol.Heartbeat) with { Resource = resource, InvoiceReferences = references }), HttpStatusCode.OK);
        await Expect(Mutate(owner, $"{registrations}/{id:D}/bind-resource", resource), HttpStatusCode.OK);
        async Task<JsonElement> Connection() => (await Json(owner, connect + "/catalog/accountingsuite"))
            .GetProperty("accountingSuiteOffer").GetProperty("connection");
        Assert.Equal("Awaiting Mapping", (await Connection()).GetProperty("status").GetString());
        var classId = await Add(owner, MasterPath(company.Subscriber, company.Company), "dimensions", "ACS-CLASS",
            new { dimensionType = "Class" });
        await Expect(Mutate(owner, connect + "/accountingsuite/mappings", new SuiteMappingInput(id, company.Branch,
            company.Customer, company.Item, company.Unit, 0, true, "SalesInvoice", classId), HttpMethod.Put), HttpStatusCode.OK);
        var connection = await Connection();
        Assert.Equal("Connected", connection.GetProperty("status").GetString());
        var ready = Assert.Single(connection.GetProperty("documents").EnumerateArray());
        Assert.Equal("SalesInvoice", ready.GetProperty("documentType").GetString());
        Assert.True(ready.GetProperty("automatic").GetBoolean());

        var wallet = await Balance(owner, company.Subscriber);
        var form = Input(company, "SalesInvoice") with { ClassId = classId };
        var invoice = await CommitDocument(owner, company, "SalesInvoice", form, await DocPreview(owner, company, "SalesInvoice", form));
        var document = invoice.GetProperty("id").GetGuid();
        var detail = connect + $"/accounting/jobs/{document:D}";
        var create = await Claim("New");
        Assert.Equal(keys[12], create.Payload.GetProperty("Class_Key").GetGuid());
        Assert.Equal(keys[13], create.Payload.GetProperty("LineItems")[0].GetProperty("Class_Key").GetGuid());
        await Expect(Permit(create, "Create"), HttpStatusCode.NoContent);
        await Expect(Permit(create, "Create"), HttpStatusCode.Conflict);
        var providerId = Guid.NewGuid();
        await Expect(Report(create, new("Found", providerId, "SYN-1", false, create.Payload)), HttpStatusCode.NoContent);
        var post = await Claim("Draft");
        Assert.Equal(providerId, post.DraftKey);
        await Expect(Permit(post, "Post"), HttpStatusCode.NoContent);
        await Expect(Permit(post, "Post"), HttpStatusCode.Conflict);
        await Expect(Report(post, new("Unavailable")), HttpStatusCode.NoContent);
        Assert.Equal("UncertainExternalOutcome", (await Json(owner, detail)).GetProperty("status").GetString());
        await Expect(Mutate(owner, detail + "/retry", new { mode = "retry" }), HttpStatusCode.Conflict);
        await Expect(Mutate(owner, detail + "/retry", new { mode = "verify" }), HttpStatusCode.Accepted);
        var verify = await Claim("Verify");
        await Expect(Permit(verify, "Post"), HttpStatusCode.Conflict);
        await Expect(Report(verify, new("Found", providerId, "SYN-1", true, verify.Payload)), HttpStatusCode.NoContent);
        await Expect(Report(verify, new("Found", providerId, "SYN-1", true, verify.Payload)), HttpStatusCode.Conflict);
        var verified = await Json(owner, detail);
        Assert.Equal("Synchronized", verified.GetProperty("status").GetString());
        Assert.Equal(providerId.ToString("N"), verified.GetProperty("identity").GetProperty("externalId").GetString());
        await Expect(Mutate(owner, connect + "/reconciliation/jobs", new { documentId = document, key = Guid.NewGuid() }), HttpStatusCode.Accepted);
        var reconcile = await Claim("Verify");
        await Expect(Permit(reconcile, "Post"), HttpStatusCode.Conflict);
        var changed = System.Text.Json.Nodes.JsonNode.Parse(reconcile.Payload.GetRawText())!.AsObject();
        changed["DocumentTotal"] = 0.01m;
        await Expect(Report(reconcile, new("Found", providerId, "SYN-1", true,
            JsonSerializer.SerializeToElement(changed))), HttpStatusCode.NoContent);
        var register = await Json(owner, connect + "/reconciliation/documents/" + document.ToString("D"));
        Assert.Contains("Mismatch", register.GetRawText());
        Assert.Equal("Synchronized", (await Json(owner, detail)).GetProperty("status").GetString());
        Assert.Equal(wallet - 1, await Balance(owner, company.Subscriber));
        await Expect(Send("heartbeat", Message(BridgeProtocol.Heartbeat) with
        {
            Resource = resource with { Schema = new string('B', 64) }, InvoiceReferences = references
        }), HttpStatusCode.OK);
        connection = await Connection();
        Assert.Equal("Resource Changed", connection.GetProperty("status").GetString());
        Assert.Empty(connection.GetProperty("documents").EnumerateArray());
    }

    [PostgresFact]
    public async Task AccountingSuiteMarketplaceAndBridgeEnforceOneRegistrationPerSubscriber()
    {
        using var owner = await BillingBuyer();
        using var otherOwner = await BillingBuyer();
        using var starterOwner = await BillingBuyer("starter");
        var company = await PaidCompany(owner, "ACS-BRIDGE");
        var otherAccount = await PaidCompany(otherOwner, "ACS-ISOLATED");
        var secondCompany = await CreateCompany(owner, company.Subscriber, "ACS-SIBLING");
        var checkout = await StartOrder(starterOwner, "/api/billing", Order("InitialSubscription"));
        var paid = await Simulate(starterOwner, checkout.GetProperty("id").GetGuid(), "paid");
        var starterSubscriber = paid.GetProperty("subscriberId").GetGuid();
        var starterCompany = await CreateCompany(starterOwner, starterSubscriber, "ACS-STARTER");
        var path = ConnectPath(company);
        var otherPath = ConnectPath(otherAccount);
        var siblingPath = $"/api/workspace/{company.Subscriber}/companies/{secondCompany}/connect";
        var starterPath = $"/api/workspace/{starterSubscriber}/companies/{starterCompany}/connect";
        const string registrations = "/bridge/registrations";
        const string listing = "/catalog/accountingsuite";
        await ApproveIntegration(owner, path, "accountingsuite");
        await ApproveIntegration(owner, siblingPath, "accountingsuite");
        await ApproveIntegration(otherOwner, otherPath, "accountingsuite");
        await ApproveIntegration(starterOwner, starterPath, "accountingsuite");

        var card = await Json(owner, path + listing);
        Assert.Equal("Planned", card.GetProperty("availability").GetString());
        Assert.Equal("Desktop Agent Adapter", card.GetProperty("deployment").GetString());
        Assert.False(card.GetProperty("canConnect").GetBoolean());
        var offer = card.GetProperty("accountingSuiteOffer");
        Assert.True(offer.GetProperty("includedInCurrentPlan").GetBoolean());
        Assert.False(offer.GetProperty("checkoutAvailable").GetBoolean());
        Assert.Equal(1, offer.GetProperty("maxRegistrationsPerSubscriber").GetInt32());
        await Expect(Mutate(owner, path + listing + "/authorize", new { }), HttpStatusCode.NotFound);
        var starterCard = await Json(starterOwner, starterPath + listing);
        Assert.False(starterCard.GetProperty("accountingSuiteOffer").GetProperty("includedInCurrentPlan").GetBoolean());

        static string Key() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        static object Registration(string fingerprint) => new
        {
            publicKeyFingerprint = fingerprint, agentVersion = "1.0", installedAdapters = new[] { new { code = "accountingsuite", version = "1" } }
        };

        var key = Key();
        await Expect(Mutate(owner, path + registrations, new { publicKeyFingerprint = key, agentVersion = "1.0",
            serviceRoot = "http://localhost/unused-test/odata/standard.odata" }), HttpStatusCode.BadRequest);
        await Expect(Mutate(starterOwner, starterPath + registrations, Registration(key)), HttpStatusCode.NotFound);
        using var registered = await Mutate(owner, path + registrations, Registration(key));
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        using var entry = JsonDocument.Parse(await registered.Content.ReadAsStringAsync());
        var id = entry.RootElement.GetProperty("id").GetGuid();
        Assert.Equal("Pending Agent Approval", entry.RootElement.GetProperty("status").GetString());

        await Expect(Mutate(owner, siblingPath + registrations, Registration(Key())), HttpStatusCode.Conflict);
        await Expect(Mutate(otherOwner, otherPath + registrations, Registration(key)), HttpStatusCode.Conflict);
        await Expect(Mutate(otherOwner, path + registrations + $"/{id}/revoke"), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, siblingPath + registrations + $"/{id}/revoke"), HttpStatusCode.NotFound);
        Assert.Empty((await Json(owner, siblingPath + registrations)).GetProperty("items").EnumerateArray());
        await Expect(Mutate(otherOwner, otherPath + registrations, Registration(Key())), HttpStatusCode.Created);

        await Expect(Mutate(owner, path + registrations + $"/{id}/revoke"), HttpStatusCode.OK);
        await Expect(Mutate(owner, siblingPath + registrations, Registration(Key())), HttpStatusCode.Created);
    }

    [PostgresFact]
    public async Task AccountingSuiteProductionReadsRequireTenantCompanyAndRoleAccess()
    {
        using var setup = await BillingBuyer();
        var company = await PaidCompany(setup, "ACS-PROD");
        var unrelatedCompany = await CreateCompany(setup, company.Subscriber, "ACS-OTHER");
        var order = Input(company, "SalesOrder");
        var fixtureOrder = await CommitDocument(setup, company, "SalesOrder", order, await DocPreview(setup, company, "SalesOrder", order));
        var me = await Json(setup, "/api/auth/me");
        var ownerId = me.GetProperty("id").GetGuid();
        var ownerEmail = me.GetProperty("email").GetString()!;
        var manager = NewIdentity(Email("acs-unassigned"));
        var reader = NewIdentity(Email("acs-reader"));
        manager.DevelopmentFixture = reader.DevelopmentFixture = false;
        var (foreignTenant, foreignUser, foreignEmail) = await SeedSubscriber();
        using var foreignSetup = Browser();
        await Login(foreignSetup, foreignEmail, _password);
        var foreignCompany = await CreateCompany(foreignSetup, foreignTenant, "ACS-FOREIGN");
        await Db(async db =>
        {
            await db.Subscribers.Where(x => x.Id == company.Subscriber || x.Id == foreignTenant)
                .ExecuteUpdateAsync(setter => setter.SetProperty(x => x.DevelopmentFixture, false));
            await db.Users.Where(x => x.Id == ownerId || x.Id == foreignUser)
                .ExecuteUpdateAsync(setter => setter.SetProperty(x => x.DevelopmentFixture, false));
            db.AddRange(manager, reader,
                new SubscriberMembership { SubscriberId = company.Subscriber, UserId = manager.Id, RoleId = Permissions.Administrator },
                new SubscriberMembership { SubscriberId = company.Subscriber, UserId = reader.Id, RoleId = "readonly" },
                new CompanyMembership { SubscriberId = company.Subscriber, CompanyId = unrelatedCompany, UserId = manager.Id },
                new CompanyMembership { SubscriberId = company.Subscriber, CompanyId = company.Company, UserId = reader.Id });
            await db.SaveChangesAsync();
        });
        var saved = await CommitDocument(setup, company, "SalesOrder", order, await DocPreview(setup, company, "SalesOrder", order));
        var id = saved.GetProperty("id").GetGuid();

        await using var production = Host("Production");
        HttpClient Client() => production.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var owner = Client();
        using var outsider = Client();
        using var unassigned = Client();
        using var readOnly = Client();
        var path = ConnectPath(company) + "/accountingsuite";
        var handoffPath = path + $"/documents/SalesOrder/{id}/handoff";
        await Expect(owner.GetAsync(handoffPath), HttpStatusCode.Unauthorized);
        await Login(owner, ownerEmail, _password);
        await Login(outsider, foreignEmail, _password);
        await Login(unassigned, manager.Identity.Email, _password);
        await Login(readOnly, reader.Identity.Email, _password);

        using var contract = await owner.GetAsync(path + "/contract");
        Assert.Equal(HttpStatusCode.OK, contract.StatusCode);
        Assert.True(contract.Headers.CacheControl is { Private: true, NoStore: true });
        var otherPath = $"/api/workspace/{foreignTenant}/companies/{foreignCompany}/connect/accountingsuite";
        await Expect(outsider.GetAsync(otherPath + "/contract"), HttpStatusCode.OK);
        await Expect(owner.GetAsync(otherPath + "/contract"), HttpStatusCode.NotFound);
        var handoff = await Json(owner, handoffPath);
        Assert.False(handoff.GetProperty("transferAvailable").GetBoolean());
        var fields = handoff.GetProperty("fields");
        Assert.False(fields.GetProperty("header").TryGetProperty("customHeader", out _));
        Assert.False(fields.GetProperty("lines")[0].TryGetProperty("customLine", out _));
        await Expect(owner.GetAsync(path + $"/documents/SalesOrder/{fixtureOrder.GetProperty("id").GetGuid()}/handoff"), HttpStatusCode.NotFound);
        await Expect(owner.GetAsync($"/api/workspace/{company.Subscriber}/companies/{unrelatedCompany}/connect/accountingsuite/documents/SalesOrder/{id}/handoff"),
            HttpStatusCode.NotFound);
        await Expect(outsider.GetAsync(handoffPath), HttpStatusCode.NotFound);
        await Expect(unassigned.GetAsync(handoffPath), HttpStatusCode.NotFound);
        await Expect(readOnly.GetAsync(handoffPath), HttpStatusCode.NotFound);
        await Expect(readOnly.GetAsync(path + "/contract"), HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task AccountingSuitePreviewUsesOnlyTheCompanyCommittedInvoiceAndConsumesNoCredits()
    {
        using var owner = await BillingBuyer();
        var company = await PaidCompany(owner, "ACCTSUITE");
        var discount = await Add(owner, MasterPath(company.Subscriber, company.Company), "discount-groups", "FIVE",
            Discount("Percentage", "5", "Line"));
        var form = Input(company, "SalesInvoice");
        form = form with { Lines = [form.Lines![0] with { DiscountGroupIds = [discount] }] };
        var quote = await DocPreview(owner, company, "SalesInvoice", form);
        var record = await CommitDocument(owner, company, "SalesInvoice", form, quote);
        var id = record.GetProperty("id").GetGuid();
        var wallet = await Balance(owner, company.Subscriber);
        var path = ConnectPath(company) + "/accountingsuite";
        var contract = await Json(owner, path + "/contract");
        Assert.Equal("WindowsBridgeRequired", contract.GetProperty("transport").GetString());
        Assert.Equal(3, contract.GetProperty("modules").GetArrayLength());

        var previewPath = path + $"/sales-invoices/{id}/preview";
        var draft = await Json(owner, previewPath);
        Assert.Equal("DraftPreview", draft.GetProperty("status").GetString());
        Assert.Equal(106.40m, draft.GetProperty("providerValues").GetProperty("header").GetProperty("DocumentTotal").GetDecimal());
        var evidence = await Json(owner, draft.GetProperty("fiscalEvidencePath").GetString()!);
        Assert.True(evidence.GetProperty("integrityVerified").GetBoolean());
        Assert.Equal(wallet, await Balance(owner, company.Subscriber));

        var (otherSubscriber, _, email) = await SeedSubscriber();
        using var outsider = Browser();
        await Login(outsider, email, _password);
        var otherCompany = await CreateCompany(outsider, otherSubscriber, "OTHERACS");
        await Expect(outsider.GetAsync(previewPath), HttpStatusCode.NotFound);
        await Expect(outsider.GetAsync($"/api/workspace/{otherSubscriber}/companies/{otherCompany}/connect/accountingsuite/sales-invoices/{id}/preview"),
            HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task AccountingSuiteHandoffPreservesTheReadOnlyOrderInvoiceAndCreditMemoChain()
    {
        using var owner = await BillingBuyer();
        var company = await PaidCompany(owner, "ACCTCHAIN");
        var basePath = ConnectPath(company) + "/accountingsuite/documents/";
        var startingCredits = await Balance(owner, company.Subscriber);

        async Task<JsonElement> CommitAndReadHandoff(string type, DocumentInput form)
        {
            var quote = await DocPreview(owner, company, type, form);
            var record = await CommitDocument(owner, company, type, form, quote);
            var id = record.GetProperty("id").GetGuid();
            var path = basePath + $"{type}/{id}/handoff";
            var handoff = await Json(owner, path);
            Assert.Equal(id.ToString("N"), handoff.GetProperty("sourceReference").GetString());
            Assert.Equal(record.GetProperty("number").GetString(), handoff.GetProperty("number").GetString());
            Assert.Equal(DocumentRules.Action(type), handoff.GetProperty("action").GetString());
            Assert.True(handoff.GetProperty("sourceReadOnly").GetBoolean());
            Assert.False(handoff.GetProperty("transferAvailable").GetBoolean());
            Assert.Equal("NotRequired", handoff.GetProperty("destinationEditLock").GetString());
            Assert.NotEqual(Guid.Empty, handoff.GetProperty("accountingOperationId").GetGuid());
            Assert.Equal(handoff.GetRawText(), (await Json(owner, path)).GetRawText());
            await Expect(Mutate(owner, company.Path + $"/{type}/{id}", form, HttpMethod.Put), HttpStatusCode.NotFound);
            return handoff;
        }

        var order = await CommitAndReadHandoff("SalesOrder", Input(company, "SalesOrder"));
        var orderId = Guid.ParseExact(order.GetProperty("sourceReference").GetString()!, "N");
        var orderLine = order.GetProperty("lineReferences")[0].GetProperty("id").GetGuid();
        Assert.Equal(JsonValueKind.Null, order.GetProperty("fiscalEvidencePath").ValueKind);
        Assert.Equal(startingCredits, await Balance(owner, company.Subscriber));

        var sourceLine = new DocumentLineInput(company.Item, company.Unit, "1", null, null, null, null, SourceLineId: orderLine);
        var invoiceForm = Input(company, "SalesInvoice") with { SourceDocumentId = orderId, Lines = [sourceLine] };
        var invoice = await CommitAndReadHandoff("SalesInvoice", invoiceForm);
        var invoiceId = Guid.ParseExact(invoice.GetProperty("sourceReference").GetString()!, "N");
        var invoiceLine = invoice.GetProperty("lineReferences")[0].GetProperty("id").GetGuid();
        Assert.Equal(orderId, invoice.GetProperty("relationship").GetProperty("sourceDocumentId").GetGuid());
        Assert.Equal(orderLine, invoice.GetProperty("relationship").GetProperty("sourceLines")[0].GetProperty("sourceLineId").GetGuid());
        Assert.Equal(112m, invoice.GetProperty("fields").GetProperty("header").GetProperty("total").GetDecimal());
        Assert.Equal(startingCredits - 1, await Balance(owner, company.Subscriber));

        var memoForm = Input(company, "CreditMemo") with { CustomerId = null, SourceDocumentId = invoiceId,
            AdjustmentKind = "Return", AdjustmentReason = "Synthetic return", Lines = [sourceLine with { SourceLineId = invoiceLine }] };
        var memo = await CommitAndReadHandoff("CreditMemo", memoForm);
        Assert.Equal("Reversal", memo.GetProperty("financialDirection").GetString());
        Assert.Equal(invoiceId, memo.GetProperty("relationship").GetProperty("sourceDocumentId").GetGuid());
        Assert.Equal(invoiceLine, memo.GetProperty("relationship").GetProperty("sourceLines")[0].GetProperty("sourceLineId").GetGuid());
        Assert.Equal(startingCredits - 2, await Balance(owner, company.Subscriber));
        await Expect(owner.GetAsync(basePath + $"CreditMemo/{orderId}/handoff"), HttpStatusCode.NotFound);
    }
}
