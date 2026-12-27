using System.Net;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Billing;
using Embm.EFiscal.Api.Modules.CompanyConfiguration;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed partial class IdentityTenantTests
{
    [PostgresFact]
    public async Task VendorCanEditArchiveAndRestoreAManualConnectionRequest()
    {
        const string path = "/api/vendor/onboarding/requests";
        using var vendor = await ConnectorVendor(TenantEndpoints.OnboardClients);
        using var ungranted = await ConnectorVendor();
        var input = new { companyName = "Fixture register " + Guid.NewGuid().ToString("N"), contactName = "Fixture Contact",
            email = Email("request-register"), phone = "09000000000", connection = "Standalone eFiscal", notes = "Initial note" };
        await Expect(Mutate(ungranted, path + "/manual", input), HttpStatusCode.Forbidden);
        var request = await RequestJson(vendor, path + "/manual", input);
        var id = request.GetProperty("id").GetGuid();
        await Expect(Mutate(vendor, $"{path}/{id}", input with { notes = "Updated note" }, HttpMethod.Put), HttpStatusCode.NoContent);
        await Expect(Mutate(vendor, $"{path}/{id}", method: HttpMethod.Delete), HttpStatusCode.NoContent);
        Assert.DoesNotContain((await Json(vendor, path)).GetProperty("items").EnumerateArray(), row => row.GetProperty("id").GetGuid() == id);
        var deleted = Assert.Single((await Json(vendor, path + "?deleted=true")).GetProperty("items").EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == id);
        Assert.Equal("Updated note", deleted.GetProperty("notes").GetString());
        await Expect(Mutate(vendor, $"{path}/{id}/contacted", method: HttpMethod.Put), HttpStatusCode.NotFound);
        await Expect(Mutate(vendor, $"{path}/{id}/restore"), HttpStatusCode.NoContent);
        Assert.Contains((await Json(vendor, path)).GetProperty("items").EnumerateArray(), row => row.GetProperty("id").GetGuid() == id);
    }

    [PostgresFact]
    public async Task VendorStartsOnboardingWithoutPublicRequestAndSmtpFailureStaysUnconfirmed()
    {
        using var manual = _app.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Identity:AllowRealTrialEmails"] = "true",
                ["ClientIntake:PublicOrigin"] = "https://onboarding.example.test",
                ["ClientIntake:Smtp:EnableOnboardingDelivery"] = "true",
                ["ClientIntake:Mailbox"] = "official@example.test"
            })));
        using var account = await ConnectorVendor(TenantEndpoints.OnboardClients);
        using var vendor = manual.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anonymous = manual.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var vendorEmail = (await Json(account, "/api/auth/me")).GetProperty("email").GetString();
        await Expect(Mutate(vendor, "/api/auth/vendor/login", new { email = vendorEmail, password = _password }), HttpStatusCode.NoContent);
        var email = Email("direct-vendor-intake");
        var input = new { operationId = Guid.NewGuid(), companyName = "Fictional Direct Setup", contactName = "Fictional Owner",
            email, phone = "09000000000", userLimit = 4 };
        const string path = "/api/vendor/onboarding/requests";
        await Expect(Mutate(anonymous, path, input), HttpStatusCode.Unauthorized);
        var started = await RequestJson(vendor, path, input);
        var subscriber = started.GetProperty("subscriberId").GetGuid();
        Assert.Equal(subscriber, (await RequestJson(vendor, path, input)).GetProperty("subscriberId").GetGuid());
        var setupPath = path + "/" + input.operationId;
        await Expect(Mutate(vendor, setupPath + "/resend-confirmation"), HttpStatusCode.Conflict);
        using var scope = manual.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<OnboardingMail>().ProcessNext(CancellationToken.None);
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var setup = await Json(vendor, setupPath + "/setup");
            if (setup.GetProperty("emailDelivery").GetString() == "DeliveryUnconfirmed") break;
            await Task.Delay(100);
        }
        var result = await Json(vendor, setupPath + "/setup");
        Assert.Equal("DeliveryUnconfirmed", result.GetProperty("emailDelivery").GetString());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("emailConfirmedAt").ValueKind);
        await Db(async db =>
        {
            var job = await db.Set<OnboardingMailJob>().SingleAsync(x => x.SubscriberId == subscriber && x.TargetId == input.operationId);
            Assert.Null(job.Payload);
            Assert.Equal("DeliveryUnconfirmed", job.State);
        });
    }

    private static object IntakeProfile(string? logo = null) => new
    {
        address = "Synthetic registered office", tin = "000-000-000", vatStatus = "VAT",
        rdoCode = "001", registrationDetails = "Synthetic BIR registration reference", businessClassification = "Corporation", logo
    };

    private static FirstDocumentSeries[] IntakeNumbering(DateOnly date) =>
        [new("SalesInvoice", "SI-", 6, 1, date), new("SalesOrder", "SO-", 6, 1, date), new("CreditMemo", "CM-", 6, 1, date)];

    private string IntakeMailCode(string email, string subject, string pattern)
    {
        var envelope = Directory.GetFiles(_mail, "*.json").Select(File.ReadAllText)
            .Select(content => JsonSerializer.Deserialize<JsonElement>(content)).Single(x =>
                x.GetProperty("recipient").GetString() == email && x.GetProperty("subject").GetString() == subject);
        return System.Text.RegularExpressions.Regex.Match(envelope.GetProperty("body").GetString()!, pattern).Value;
    }

    [PostgresFact]
    public async Task ManualPayAsYouGoCountsOnlyCommittedInvoicesAtTheirOriginalRate()
    {
        using var vendor = await ConnectorVendor(TenantEndpoints.OnboardClients, VendorBillingEndpoints.Manage);
        using var onboardingOnly = await ConnectorVendor(TenantEndpoints.OnboardClients);
        using var client = _app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = Email("metered-client");
        using var submitted = await Mutate(client, "/api/connection-requests", new
        {
            companyName = "Synthetic Metered Company", contactName = "Synthetic Contact", email,
            phone = "09000000000", connection = "Standalone eFiscal", contactConsent = true, profile = IntakeProfile()
        });
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        var request = await submitted.Content.ReadFromJsonAsync<JsonElement>();
        var reference = request.GetProperty("reference").GetGuid();
        var intake = "/api/vendor/onboarding/requests/" + reference;
        await Expect(Mutate(vendor, intake + "/contacted", method: HttpMethod.Put), HttpStatusCode.NoContent);
        var subscriber = (await RequestJson(vendor, intake + "/prepare", new { userLimit = 3 })).GetProperty("subscriberId").GetGuid();
        await Expect(Mutate(client, "/api/connection-requests/confirm-email", new { request = reference,
            code = IntakeMailCode(email, "Confirm your eFiscal onboarding", @"\b[0-9]{8}\b") }), HttpStatusCode.NoContent);
        var create = $"/api/vendor/onboarding/{subscriber}/companies";
        using var created = await Mutate(vendor, create, Form("METERED") with { Numbering = IntakeNumbering(ManilaToday()) });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var company = await created.Content.ReadFromJsonAsync<JsonElement>();
        var companyId = company.GetProperty("id").GetGuid();
        var branch = company.GetProperty("branchId").GetGuid();
        await Expect(Mutate(vendor, $"{create}/{companyId}/invitations", new { email, roleId = "owner" }), HttpStatusCode.Accepted);
        await Expect(Mutate(client, "/api/invitations/register", new InvitationRegistration(Mail(email, "Your eFiscal invitation"),
            "Synthetic Contact", "09000000000", _password, _password, true, true,
            IntakeMailCode(email, "Your eFiscal invitation", @"\b[0-9A-F]{16}\b"), email)), HttpStatusCode.NoContent);
        await Login(client, email, _password);
        await Expect(Mutate(client, $"/api/workspace/{subscriber}/context", new { companyId, branchId = branch }), HttpStatusCode.NoContent);
        var fixture = await ConfigureDocumentCompany(client, subscriber, companyId, branch);
        const string invoiceType = "SalesInvoice";
        const string orderType = "SalesOrder";
        const string memoType = "CreditMemo";
        var invoice = Input(fixture, invoiceType) with { Date = ManilaToday() };
        var stale = await DocPreview(client, fixture, invoiceType, invoice);
        var billing = $"/api/vendor/billing/wallets/{subscriber}/manual-billing";
        var first = new ManualBillingChange(0, "payAsYouGo", 1.25m);
        await Expect(client.GetAsync(billing), HttpStatusCode.Forbidden);
        await Expect(Mutate(onboardingOnly, billing, first, HttpMethod.Put), HttpStatusCode.Forbidden);
        await Expect(vendor.GetAsync(billing.Replace(subscriber.ToString(), Guid.NewGuid().ToString())), HttpStatusCode.NotFound);
        await Expect(Mutate(vendor, billing, first with { InvoiceRate = 1.257m }, HttpMethod.Put), HttpStatusCode.BadRequest);
        await Expect(Mutate(vendor, billing, first, HttpMethod.Put), HttpStatusCode.OK);
        await Expect(Mutate(client, fixture.Path + "/SalesInvoice/commit", Operation(invoice, stale)), HttpStatusCode.Conflict);
        var review = await DocPreview(client, fixture, invoiceType, invoice);
        Assert.Equal(1.25m, review.GetProperty("billingChargePhp").GetDecimal());
        Assert.Equal(0, review.GetProperty("credits").GetInt32());
        Assert.Equal(0, (await Json(vendor, billing)).GetProperty("invoices").GetInt64());
        var options = await Json(client, fixture.Path + "/SalesInvoice/options");
        Assert.True(options.GetProperty("canCommit").GetBoolean());
        Assert.Equal(1.25m, options.GetProperty("billingChargePhp").GetDecimal());
        var key = Guid.NewGuid().ToString("N");
        var saved = await CommitDocument(client, fixture, invoiceType, invoice, review, key);
        Assert.Equal(0, saved.GetProperty("credits").GetInt32());
        Assert.True(saved.GetProperty("payAsYouGo").GetBoolean());
        var second = new ManualBillingChange(1, "payAsYouGo", 2.50m);
        await Expect(Mutate(vendor, billing, second, HttpMethod.Put), HttpStatusCode.OK);
        await Expect(Mutate(vendor, billing, first, HttpMethod.Put), HttpStatusCode.Conflict);
        Assert.Equal(saved.GetProperty("id").GetGuid(),
            (await CommitDocument(client, fixture, invoiceType, invoice, review, key)).GetProperty("id").GetGuid());
        var fresh = await DocPreview(client, fixture, invoiceType, invoice);
        Assert.Equal(2.50m, fresh.GetProperty("billingChargePhp").GetDecimal());
        await CommitDocument(client, fixture, invoiceType, invoice, fresh);
        var order = Input(fixture, orderType) with { Date = invoice.Date };
        await CommitDocument(client, fixture, orderType, order, await DocPreview(client, fixture, orderType, order));
        var invoiceId = saved.GetProperty("id").GetGuid();
        var original = await Json(client, fixture.Path + "/SalesInvoice/" + invoiceId + "/source-lines");
        var memo = Input(fixture, memoType) with { Date = invoice.Date, CustomerId = null, SourceDocumentId = invoiceId,
            AdjustmentKind = "Return", AdjustmentReason = "Synthetic return",
            Lines = [new(fixture.Item, fixture.Unit, "1", null, null, null, null,
                SourceLineId: original.GetProperty("lines")[0].GetProperty("id").GetGuid())] };
        var memoReview = await DocPreview(client, fixture, memoType, memo);
        Assert.Equal(0m, memoReview.GetProperty("billingChargePhp").GetDecimal());
        await CommitDocument(client, fixture, memoType, memo, memoReview);
        Assert.Equal(0, await Balance(client, subscriber));
        var posted = saved.GetProperty("committedAt").GetDateTimeOffset().ToOffset(TimeSpan.FromHours(8));
        var monthly = await Json(vendor, $"{billing}?year={posted.Year}&month={posted.Month}");
        Assert.Equal(2, monthly.GetProperty("invoices").GetInt64());
        Assert.Equal(3.75m, monthly.GetProperty("total").GetDecimal());
        Assert.Equal(2, monthly.GetProperty("rates").GetArrayLength());
        var annual = await Json(vendor, $"{billing}?year={posted.Year}");
        Assert.Equal(3.75m, annual.GetProperty("total").GetDecimal());
        var previous = posted.AddMonths(-1);
        Assert.Equal(0, (await Json(vendor, $"{billing}?year={previous.Year}&month={previous.Month}")).GetProperty("invoices").GetInt64());
        await Expect(Mutate(vendor, billing, new ManualBillingChange(2, "credits", null), HttpMethod.Put), HttpStatusCode.OK);
        var prepaid = await DocPreview(client, fixture, invoiceType, invoice);
        Assert.Equal(1, prepaid.GetProperty("credits").GetInt32());
        await Expect(Mutate(client, fixture.Path + "/SalesInvoice/commit", Operation(invoice, prepaid)), HttpStatusCode.Conflict);
        Assert.Equal(3.75m, (await Json(vendor, $"{billing}?year={posted.Year}")).GetProperty("total").GetDecimal());
    }

    [PostgresFact]
    public async Task VendorReviewsConnectionRequestAndFundsClientWithoutCheckout()
    {
        var notificationDirectory = Path.Combine(_mail, "intake");
        using var manual = _app.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Billing:EnableSelfServiceCheckout"] = "false",
                ["Billing:EnableTestOffers"] = "true",
                ["Identity:AllowRealTrialEmails"] = "true",
                ["Identity:PublicOrigin"] = "https://intake.example.com",
                ["ClientIntake:Mailbox"] = "intake@example.test",
                ["ClientIntake:DevelopmentMailbox"] = notificationDirectory,
                ["ClientIntake:PublicOrigin"] = "https://intake.example.com",
                ["ClientIntake:Smtp:Host"] = "smtp.example.test",
                ["ClientIntake:Smtp:Sender"] = "intake@example.test",
                ["ClientIntake:Smtp:ApprovedRelays:0:Host"] = "alternate-smtp.example.test",
                ["ClientIntake:Smtp:ApprovedRelays:0:Port"] = "465",
                ["ClientIntake:Smtp:ApprovedRelays:0:Sender"] = "alternate@example.test",
            })));
        using var contact = manual.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var vendorAccount = await ConnectorVendor(TenantEndpoints.OnboardClients, VendorBillingEndpoints.Manage,
            Modules.Reporting.VendorRegulatorAccess.Manage);
        using var vendor = manual.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var onboardingEmail = (await Json(vendorAccount, "/api/auth/me")).GetProperty("email").GetString();
        await Expect(Mutate(vendor, "/api/auth/vendor/login", new { email = onboardingEmail, password = _password }), HttpStatusCode.NoContent);
        using var ungranted = await ConnectorVendor();
        using var onboardingOnly = await ConnectorVendor(TenantEndpoints.OnboardClients);
        using var emailManager = await ConnectorVendor(OfficialEmail.Manage);
        using var mailSettings = manual.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        const string official = "/api/vendor/official-email";
        const string inbox = "/api/vendor/onboarding/requests";
        var email = Email("manual-client").Replace("@example.test", "@example.com", StringComparison.Ordinal);
        var vendorEmail = (await Json(emailManager, "/api/auth/me")).GetProperty("email").GetString();
        await Expect(Mutate(mailSettings, "/api/auth/vendor/login", new { email = vendorEmail, password = _password }), HttpStatusCode.NoContent);
        await Expect(onboardingOnly.GetAsync(official), HttpStatusCode.Forbidden);
        await Expect(Mutate(onboardingOnly, official, new { email, expectedRevision = 0 }, HttpMethod.Put), HttpStatusCode.Forbidden);
        var existing = await Json(mailSettings, official);
        var revision = existing.GetProperty("revision").GetInt32();
        var officialAddress = Email("official").Replace("@example.test", "@example.com", StringComparison.Ordinal);
        await Expect(Mutate(mailSettings, official, new { email = "Name <mail@example.test>", expectedRevision = revision }, HttpMethod.Put),
            HttpStatusCode.BadRequest);
        await Expect(Mutate(mailSettings, official, new { email = officialAddress, expectedRevision = revision }, HttpMethod.Put), HttpStatusCode.OK);
        await Expect(Mutate(mailSettings, official, new { email = Email("stale"), expectedRevision = revision }, HttpMethod.Put), HttpStatusCode.Conflict);
        var relayPassword = Guid.NewGuid().ToString("N");
        using (var saved = await Mutate(mailSettings, official, new { email = officialAddress, expectedRevision = revision + 1,
                   smtpUsername = "relay@example.test", smtpPassword = relayPassword }, HttpMethod.Put))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var json = await saved.Content.ReadAsStringAsync();
            Assert.DoesNotContain(relayPassword, json);
            using var view = JsonDocument.Parse(json);
            Assert.Equal("smtp.example.test", view.RootElement.GetProperty("smtpHost").GetString());
            Assert.True(view.RootElement.GetProperty("smtpPasswordConfigured").GetBoolean());
        }
        await Db(async db =>
        {
            var protectedProfile = await db.Set<OfficialEmailSettings>().Where(x => x.DevelopmentFixture)
                .Select(x => x.SmtpProfile).SingleAsync();
            Assert.NotNull(protectedProfile);
            Assert.DoesNotContain(relayPassword, protectedProfile);
        });
        var relaySettings = await Json(mailSettings, official);
        var smtpRevision = relaySettings.GetProperty("revision").GetInt32();
        Assert.Equal(2, relaySettings.GetProperty("approvedRelays").GetArrayLength());
        await Expect(Mutate(mailSettings, official, new { email = officialAddress, expectedRevision = smtpRevision,
            smtpHost = "other.example.test", smtpPort = 465, smtpSender = "alternate@example.test" }, HttpMethod.Put), HttpStatusCode.BadRequest);
        await Expect(Mutate(mailSettings, official, new { email = officialAddress, expectedRevision = smtpRevision,
            smtpHost = "alternate-smtp.example.test", smtpPort = 465, smtpSender = "intake@example.test" }, HttpMethod.Put), HttpStatusCode.BadRequest);
        await Expect(Mutate(mailSettings, official, new { email = officialAddress, expectedRevision = smtpRevision,
            smtpHost = "alternate-smtp.example.test", smtpPort = 465, smtpSender = "alternate@example.test" }, HttpMethod.Put), HttpStatusCode.OK);
        var moved = await Json(mailSettings, official);
        Assert.Equal("alternate-smtp.example.test", moved.GetProperty("smtpHost").GetString());
        Assert.Equal(465, moved.GetProperty("smtpPort").GetInt32());
        Assert.False(moved.GetProperty("smtpPasswordConfigured").GetBoolean());
        await Expect(Mutate(mailSettings, official, new { email = officialAddress, expectedRevision = smtpRevision + 1,
            smtpHost = "smtp.example.test", smtpPort = 587, smtpSender = "intake@example.test", smtpPassword = relayPassword },
            HttpMethod.Put), HttpStatusCode.OK);
        using (var test = await Mutate(mailSettings, official + "/test"))
        {
            Assert.Equal(HttpStatusCode.OK, test.StatusCode);
            var receipt = await test.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("LocalMailbox", receipt.GetProperty("delivery").GetString());
            var testReference = receipt.GetProperty("reference").GetGuid();
            using var testMail = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(notificationDirectory, $"official-email-test-{testReference:N}.json")));
            Assert.Equal(officialAddress, testMail.RootElement.GetProperty("recipient").GetString());
        }
        using (var smtpTrial = manual.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ClientIntake:Smtp:EnableDevelopmentTest"] = "true",
                ["ClientIntake:Mailbox"] = officialAddress,
            }))))
        {
            using var smtpAdmin = smtpTrial.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            await Expect(Mutate(smtpAdmin, "/api/auth/vendor/login", new { email = vendorEmail, password = _password }), HttpStatusCode.NoContent);
            var smtpSettings = await Json(smtpAdmin, official);
            Assert.Equal("Smtp", smtpSettings.GetProperty("testDelivery").GetString());
            Assert.True(smtpSettings.GetProperty("testReady").GetBoolean());
            Assert.True(smtpSettings.GetProperty("notificationReady").GetBoolean());
            var approvedRevision = smtpSettings.GetProperty("revision").GetInt32();
            await Expect(Mutate(smtpAdmin, official, new { email, expectedRevision = approvedRevision }, HttpMethod.Put), HttpStatusCode.OK);
            Assert.False((await Json(smtpAdmin, official)).GetProperty("testReady").GetBoolean());
            await Expect(Mutate(smtpAdmin, official + "/test"), HttpStatusCode.Conflict);
            await Expect(Mutate(smtpAdmin, official, new { email = officialAddress, expectedRevision = approvedRevision + 1 },
                HttpMethod.Put), HttpStatusCode.OK);
        }
        await Expect(Mutate(contact, "/api/auth/register", Registration(email)), HttpStatusCode.NotFound);
        var catalog = await Json(contact, "/api/billing/catalog");
        Assert.False(catalog.GetProperty("checkoutAvailable").GetBoolean());
        Assert.Empty(catalog.GetProperty("testOffers").EnumerateArray());
        var rdos = await Json(contact, "/api/connection-requests/rdos");
        Assert.Contains(rdos.EnumerateArray(), row => row.GetProperty("code").GetString() == "001");
        var input = new { companyName = "Synthetic Intake Company", contactName = "Synthetic Contact", email,
            phone = "09000000000", connection = "AccountingSuite / 1C", notes = "Local intake test", contactConsent = true,
            profile = IntakeProfile(SampleCompanyLogo) };
        using var standardDevelopment = Browser();
        await Expect(Mutate(standardDevelopment, "/api/connection-requests", input), HttpStatusCode.BadRequest);
        await Expect(contact.PostAsJsonAsync("/api/connection-requests", input), HttpStatusCode.BadRequest);
        await Expect(Mutate(contact, "/api/connection-requests", input with { connection = "E-commerce" }), HttpStatusCode.BadRequest);
        await Expect(Mutate(contact, "/api/connection-requests", input with { profile = IntakeProfile("https://image.example.test/logo.png") }),
            HttpStatusCode.BadRequest);
        using var submitted = await Mutate(contact, "/api/connection-requests", input);
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        var reference = (await submitted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reference").GetGuid();
        var path = inbox + "/" + reference;
        var notifier = manual.Services.GetServices<IHostedService>().OfType<ConnectionRequestMailWorker>().Single();
        var mailPath = Path.Combine(notificationDirectory, $"connection-request-{reference:N}.json");
        for (var i = 0; i < 3 && !File.Exists(mailPath); i++) await notifier.DeliverNext(default);
        using var mail = JsonDocument.Parse(await File.ReadAllTextAsync(mailPath));
        Assert.Equal(officialAddress, mail.RootElement.GetProperty("recipient").GetString());
        Assert.Equal("https://intake.example.com/portal/admin/connection-requests", mail.RootElement.GetProperty("url").GetString());
        Assert.DoesNotContain(email, mail.RootElement.GetProperty("body").GetString());
        Assert.DoesNotContain("000-000-000", mail.RootElement.GetProperty("body").GetString());
        Assert.DoesNotContain(SampleCompanyLogo, mail.RootElement.GetProperty("body").GetString());

        await Expect(contact.GetAsync(inbox), HttpStatusCode.Unauthorized);
        await Expect(ungranted.GetAsync(inbox), HttpStatusCode.Forbidden);
        var row = (await Json(vendor, inbox)).GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == reference);
        Assert.Equal(email, row.GetProperty("email").GetString());
        Assert.True(row.GetProperty("hasProfile").GetBoolean());
        Assert.False(row.TryGetProperty("profile", out _));
        await Expect(contact.GetAsync(path + "/profile"), HttpStatusCode.Unauthorized);
        await Expect(ungranted.GetAsync(path + "/profile"), HttpStatusCode.Forbidden);
        var submittedProfile = await Json(vendor, path + "/profile");
        Assert.Equal("000-000-000", submittedProfile.GetProperty("tin").GetString());
        Assert.Equal(SampleCompanyLogo, submittedProfile.GetProperty("logo").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("subscriberId").ValueKind);
        await Expect(Mutate(vendor, path + "/prepare", new { userLimit = 3 }), HttpStatusCode.Conflict);
        await Expect(Mutate(vendor, path + "/contacted", method: HttpMethod.Put), HttpStatusCode.NoContent);
        var approval = new { userLimit = 4 };
        var tenant = (await RequestJson(vendor, path + "/prepare", approval)).GetProperty("subscriberId").GetGuid();
        Assert.Equal(tenant, (await RequestJson(vendor, path + "/prepare", approval)).GetProperty("subscriberId").GetGuid());
        await Db(async db =>
        {
            Assert.False(await db.SubscriberSubscriptions.AnyAsync(x => x.SubscriberId == tenant));
            Assert.True(await db.CreditWallets.AnyAsync(x => x.SubscriberId == tenant));
            Assert.False(await db.Companies.AnyAsync(x => x.SubscriberId == tenant));
        });

        var create = $"/api/vendor/onboarding/{tenant}/companies";
        var setup = await Json(vendor, path + "/setup");
        Assert.Equal("Synthetic registered office", setup.GetProperty("profile").GetProperty("address").GetString());
        var today = ManilaToday();
        var initial = IntakeNumbering(today);
        var approved = new InvoicePermitInput(0, "QA-ONBOARDING-PTI", today, today, today.AddDays(20), "SI-", 6, 1, 20, null, null, null);
        await Expect(Mutate(vendor, create, Form("MANUAL")), HttpStatusCode.BadRequest);
        var shortSeries = Form("MANUAL") with
        {
            Numbering = [new("SalesInvoice", "SI-", 5, 1, ManilaToday()), new("SalesOrder", "SO-", 6, 1, ManilaToday()),
                new("CreditMemo", "CM-", 6, 1, ManilaToday())]
        };
        await Expect(Mutate(vendor, create, shortSeries), HttpStatusCode.BadRequest);
        Assert.Equal(SampleCompanyLogo, setup.GetProperty("profile").GetProperty("logo").GetString());
        var companyInput = Form("MANUAL") with
        {
            Numbering = initial, InvoicePermit = approved, Logo = setup.GetProperty("profile").GetProperty("logo").GetString()
        };
        await Expect(Mutate(vendor, create, companyInput with { InvoicePermit = approved with { Prefix = "WRONG-" } }), HttpStatusCode.BadRequest);
        using var created = await Mutate(vendor, create, companyInput);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var companyRow = await created.Content.ReadFromJsonAsync<JsonElement>();
        var company = companyRow.GetProperty("id").GetGuid();
        await Expect(Mutate(vendor, create, Form("OTHER") with { Numbering = initial }), HttpStatusCode.Conflict);
        var fiscalSetup = $"{create}/{company}";
        Assert.Equal("QA-ONBOARDING-PTI", (await Json(vendor, fiscalSetup + "/invoice-permit")).GetProperty("permit").GetProperty("permitNumber").GetString());
        var invite = $"{create}/{company}/invitations";
        await Expect(Mutate(vendor, invite, new { email, roleId = "owner" }), HttpStatusCode.NotFound);
        await Expect(Mutate(vendor, invite, new { email = Email("premature-operator"), roleId = Permissions.ClientOperator }), HttpStatusCode.Conflict);
        var otp = IntakeMailCode(email, "Confirm your eFiscal onboarding", @"\b[0-9]{8}\b");
        var verify = new { request = reference, code = otp };
        await Expect(Mutate(contact, "/api/connection-requests/confirm-email", verify with { code = "invalid" }), HttpStatusCode.BadRequest);
        await Expect(Mutate(contact, "/api/connection-requests/confirm-email", verify with { request = Guid.NewGuid() }), HttpStatusCode.BadRequest);
        await Expect(Mutate(contact, "/api/connection-requests/confirm-email", verify), HttpStatusCode.NoContent);
        await Expect(Mutate(contact, "/api/connection-requests/confirm-email", verify), HttpStatusCode.BadRequest);
        await Expect(Mutate(vendor, invite, new { email = Email("unapproved"), roleId = "owner" }), HttpStatusCode.NotFound);
        await Expect(Mutate(vendor, invite, new { email, roleId = "owner" }), HttpStatusCode.Accepted);
        var activation = IntakeMailCode(email, "Your eFiscal invitation", @"\b[0-9A-F]{16}\b");
        var registration = new InvitationRegistration(Mail(email, "Your eFiscal invitation"), "Synthetic Contact",
            input.phone, _password, _password, true, true, activation, email, "Finance Manager", "0280000000");
        await Expect(Mutate(contact, "/api/invitations/register", registration with { ActivationCode = null }), HttpStatusCode.BadRequest);
        await Expect(Mutate(contact, "/api/invitations/register", registration with { Username = Email("wrong-activation") }), HttpStatusCode.BadRequest);
        await Expect(Mutate(contact, "/api/invitations/register", registration), HttpStatusCode.NoContent);
        await Expect(Mutate(contact, "/api/invitations/register", registration), HttpStatusCode.BadRequest);
        await Login(contact, email, _password);
        Assert.Equal(company, (await Json(contact, "/api/workspace")).GetProperty("active").GetProperty("companyId").GetGuid());
        var teamPath = $"/api/workspace/{tenant}/team/invitations";
        var additionalEmail = Email("manual-operator");
        await Expect(Mutate(contact, teamPath, new { email = additionalEmail, roleId = Permissions.ClientOperator, companyIds = new[] { company } }),
            HttpStatusCode.NotFound);
        await Expect(Mutate(vendor, invite, new { email = additionalEmail, roleId = Permissions.ClientOperator }), HttpStatusCode.Accepted);
        var contactId = (await Json(contact, "/api/auth/me")).GetProperty("id").GetGuid();
        using var operatorBrowser = Browser();
        await Expect(Mutate(operatorBrowser, "/api/invitations/register", new InvitationRegistration(
            Mail(additionalEmail, "Your eFiscal invitation"), "Synthetic Company Operator", input.phone, _password, _password, true, true)),
            HttpStatusCode.NoContent);
        await Login(operatorBrowser, additionalEmail, _password);
        var operatorId = (await Json(operatorBrowser, "/api/auth/me")).GetProperty("id").GetGuid();
        var usersPath = fiscalSetup + "/users";
        var accessPath = usersPath + "/" + operatorId;
        var profilePath = accessPath + "/profile";
        var profileUpdate = new { fullName = "Updated Company Operator", mobile = "09000000000" };
        await Expect(Mutate(ungranted, profilePath, profileUpdate, HttpMethod.Put), HttpStatusCode.Forbidden);
        await Expect(Mutate(vendor, usersPath + "/" + contactId + "/profile", profileUpdate, HttpMethod.Put), HttpStatusCode.NotFound);
        await Expect(Mutate(vendor, profilePath, profileUpdate, HttpMethod.Put), HttpStatusCode.NoContent);
        Assert.Equal(profileUpdate.fullName, (await Json(operatorBrowser, "/api/auth/me")).GetProperty("fullName").GetString());
        await Expect(Mutate(vendor, profilePath, profileUpdate with { fullName = "Synthetic Company Operator" }, HttpMethod.Put), HttpStatusCode.NoContent);
        var listed = (await Json(vendor, usersPath)).GetProperty("members").EnumerateArray().ToArray();
        Assert.Contains(listed, member => member.GetProperty("id").GetGuid() == operatorId && member.GetProperty("assigned").GetBoolean());
        await Expect(ungranted.GetAsync(usersPath), HttpStatusCode.Forbidden);
        await Expect(vendor.GetAsync(usersPath.Replace(company.ToString(), Guid.NewGuid().ToString())), HttpStatusCode.NotFound);
        await Expect(Mutate(vendor, usersPath + "/" + contactId, method: HttpMethod.Delete), HttpStatusCode.Conflict);
        await Expect(Mutate(vendor, accessPath, new { roleId = Permissions.Administrator, suspended = false }, HttpMethod.Put), HttpStatusCode.NoContent);
        await Expect(Mutate(vendor, accessPath, method: HttpMethod.Delete), HttpStatusCode.Conflict);
        var pending = await RequestJson(vendor, invite, new { email = Email("cancelled-operator"), roleId = Permissions.ClientOperator });
        await Expect(Mutate(vendor, invite + "/" + pending.GetProperty("id").GetGuid(), method: HttpMethod.Delete), HttpStatusCode.NoContent);
        var security = $"/api/vendor/monitoring/security?companyId={company}&q=CompanyUser";
        var events = (await Json(vendor, security)).GetProperty("items").EnumerateArray().ToArray();
        Assert.Contains(events, row => row.GetProperty("action").GetString() == "CompanyUser.RoleSetToAdministrator" &&
            row.GetProperty("targetId").GetGuid() == operatorId && row.GetProperty("targetName").GetString() == "Synthetic Company Operator" &&
            row.GetProperty("actorId").GetGuid() != operatorId);
        Assert.Empty((await Json(ungranted, security)).GetProperty("items").EnumerateArray());
        var removableEmail = Email("removable-operator");
        await Expect(Mutate(vendor, invite, new { email = removableEmail, roleId = Permissions.ClientOperator }), HttpStatusCode.Accepted);
        using var removable = Browser();
        await Expect(Mutate(removable, "/api/invitations/register", new InvitationRegistration(
            Mail(removableEmail, "Your eFiscal invitation"), "Synthetic Removable Operator", input.phone, _password, _password, true, true)),
            HttpStatusCode.NoContent);
        await Login(removable, removableEmail, _password);
        var removableId = (await Json(removable, "/api/auth/me")).GetProperty("id").GetGuid();
        var removableAccess = usersPath + "/" + removableId;
        var companyPath = $"/api/workspace/{tenant}/companies/{company}";
        await Expect(removable.GetAsync(companyPath), HttpStatusCode.OK);
        await Expect(Mutate(vendor, removableAccess, new { roleId = Permissions.ClientOperator, suspended = true }, HttpMethod.Put), HttpStatusCode.NoContent);
        await Expect(removable.GetAsync(companyPath), HttpStatusCode.NotFound);
        await Expect(Mutate(vendor, removableAccess, new { roleId = Permissions.ClientOperator, suspended = false }, HttpMethod.Put), HttpStatusCode.NoContent);
        await Expect(removable.GetAsync(companyPath), HttpStatusCode.OK);
        await Expect(Mutate(vendor, removableAccess, method: HttpMethod.Delete), HttpStatusCode.NoContent);
        await Expect(removable.GetAsync(companyPath), HttpStatusCode.NotFound);
        Assert.Equal(removableId, (await Json(removable, "/api/auth/me")).GetProperty("id").GetGuid());

        var auditorEmail = Email("manual-auditor");
        await Expect(Mutate(ungranted, invite, new { email = auditorEmail, roleId = Permissions.Auditor }), HttpStatusCode.Forbidden);
        await Expect(Mutate(vendor, invite, new { email = auditorEmail, roleId = Permissions.Auditor }), HttpStatusCode.Accepted);
        var auditorInvitation = Assert.Single((await Json(vendor, invite)).GetProperty("invitations").EnumerateArray(),
            item => item.GetProperty("email").GetString() == auditorEmail);
        Assert.Equal(Permissions.Auditor, auditorInvitation.GetProperty("roleId").GetString());
        using var auditor = Browser();
        await Expect(Mutate(auditor, "/api/invitations/register", new InvitationRegistration(
            Mail(auditorEmail, "Your eFiscal invitation"), "Synthetic Auditor", input.phone, _password, _password, true, true)),
            HttpStatusCode.NoContent);
        await Login(auditor, auditorEmail, _password);
        await Expect(auditor.GetAsync(companyPath + "/documents/SalesInvoice/register"), HttpStatusCode.OK);
        await Expect(auditor.GetAsync(companyPath + $"/reports/accounting?report=sales-register&from={today:yyyy-MM-dd}&through={today:yyyy-MM-dd}"), HttpStatusCode.OK);
        var auditorOptions = await Json(auditor, companyPath + "/documents/SalesInvoice/options");
        Assert.False(auditorOptions.GetProperty("canWrite").GetBoolean());
        Assert.False(auditorOptions.GetProperty("canCommit").GetBoolean());
        await Expect(auditor.GetAsync(companyPath.Replace(company.ToString(), Guid.NewGuid().ToString()) + "/documents/SalesInvoice/register"),
            HttpStatusCode.NotFound);
        await Db(async db =>
        {
            var member = await db.SubscriberMemberships.SingleAsync(x => x.SubscriberId == tenant && x.UserId == contactId);
            Assert.Equal("Finance Manager", member.JobTitle);
            Assert.Equal("0280000000", member.OfficePhone);
        });
        var clientCompany = await Json(contact, $"/api/workspace/{tenant}/companies/{company}");
        Assert.Equal(SampleCompanyLogo, clientCompany.GetProperty("company").GetProperty("logo").GetString());
        await Expect(Mutate(contact, fiscalSetup + "/invoice-permit", approved, HttpMethod.Put), HttpStatusCode.Forbidden);
        await Expect(Mutate(contact, fiscalSetup + "/documents/numbering/SalesOrder", new { }), HttpStatusCode.Forbidden);
        var clientNumbering = $"/api/workspace/{tenant}/companies/{company}/documents/numbering";
        Assert.Equal(3, (await Json(contact, clientNumbering)).GetProperty("series").GetArrayLength());
        var seriesRevision = new SeriesInput(null, today, "SO-", 6, 1, 1);
        await Expect(Mutate(contact, clientNumbering + "/SalesOrder", seriesRevision), HttpStatusCode.Forbidden);
        await Expect(Mutate(ungranted, fiscalSetup + "/documents/numbering/SalesOrder", seriesRevision), HttpStatusCode.Forbidden);
        await Expect(Mutate(vendor, fiscalSetup + "/documents/numbering/SalesOrder", seriesRevision), HttpStatusCode.OK);
        await Expect(contact.GetAsync(inbox), HttpStatusCode.Forbidden);
        await Expect(contact.GetAsync(official), HttpStatusCode.Forbidden);
        await Expect(Mutate(contact, "/api/billing/checkout", new { }), HttpStatusCode.NotFound);
        var credits = $"/api/billing/subscribers/{tenant}/summary";
        var wallet = (await Json(contact, credits)).GetProperty("wallet");
        Assert.Equal(0, wallet.GetProperty("available").GetInt64());
        var branch = companyRow.GetProperty("branchId").GetGuid();
        await Expect(Mutate(contact, $"/api/workspace/{tenant}/context", new { companyId = company, branchId = branch }), HttpStatusCode.NoContent);
        var fixture = await ConfigureDocumentCompany(contact, tenant, company, branch);
        var master = MasterPath(tenant, company);
        const string buyerEmail = "buyer@example.com";
        var buyer = await Add(contact, master, "customers", "TRIAL-BUYER", new
        {
            classification = "Corporate", registeredName = "Synthetic Trial Buyer", email = buyerEmail
        });
        fixture = fixture with { Customer = buyer };
        var sender = new SenderProfile("Synthetic trial sender", "sender@example.com", null, "platform", null, null, null, null, [], []);
        await Expect(Mutate(contact, $"/api/workspace/{tenant}/companies/{company}/configuration/sender", new SenderUpdate(1, sender),
            HttpMethod.Put), HttpStatusCode.OK);
        var discount = await Add(contact, master, "discount-groups", "FIVE", Discount("Percentage", "5", "Line"));
        const string orderType = "SalesOrder";
        const string invoiceType = "SalesInvoice";
        const string memoType = "CreditMemo";
        var order = Input(fixture, orderType, "2") with { Date = ManilaToday(), AllowPartial = true };
        order = order with { Lines = [order.Lines![0] with { DiscountGroupIds = [discount] }] };
        var savedOrder = await CommitDocument(contact, fixture, orderType, order, await DocPreview(contact, fixture, orderType, order));
        var orderId = savedOrder.GetProperty("id").GetGuid();
        Assert.Equal("SO-000001", savedOrder.GetProperty("number").GetString());
        Assert.Equal(0, savedOrder.GetProperty("credits").GetInt32());
        var otherBuyer = await Add(contact, master, "customers", "OTHER-BUYER", new
        {
            classification = "Corporate", registeredName = "Another synthetic buyer"
        });
        var invoiceSources = fixture.Path + "/SalesInvoice/customer-sources";
        var customerOrders = await Json(contact, $"{invoiceSources}?customer={fixture.Customer}&on={order.Date:yyyy-MM-dd}&q=SO-");
        Assert.Equal(orderId, Assert.Single(customerOrders.EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Empty((await Json(contact, $"{invoiceSources}?customer={otherBuyer}")).EnumerateArray());

        var adjustment = $"/api/vendor/billing/wallets/{tenant}/adjustments";
        var grant = new WalletAdjustment(5, "manual-test", "Synthetic credit allocation");
        await Expect(Mutate(contact, adjustment, grant), HttpStatusCode.Forbidden);
        await Expect(Mutate(onboardingOnly, adjustment, grant), HttpStatusCode.Forbidden);
        await Expect(Mutate(vendor, adjustment, grant), HttpStatusCode.NoContent);
        await Expect(Mutate(vendor, adjustment, grant), HttpStatusCode.NoContent);
        Assert.Equal(5, (await Json(contact, credits)).GetProperty("wallet").GetProperty("available").GetInt64());
        Assert.Single((await Json(contact, $"/api/workspace/{tenant}/companies")).GetProperty("companies").EnumerateArray());
        var source = await Json(contact, fixture.Path + "/SalesOrder/" + orderId + "/source-lines");
        var invoice = Input(fixture, invoiceType, "2") with { Date = order.Date, SourceDocumentId = orderId,
            Lines = [new(fixture.Item, fixture.Unit, "2", null, null, [discount], null,
                SourceLineId: source.GetProperty("lines")[0].GetProperty("id").GetGuid())] };
        var invoicePreview = await DocPreview(contact, fixture, invoiceType, invoice);
        Assert.Equal("10", invoicePreview.GetProperty("totals").GetProperty("commercialDiscount").GetString());
        var invoiceRow = await CommitDocument(contact, fixture, invoiceType, invoice, invoicePreview);
        var invoiceId = invoiceRow.GetProperty("id").GetGuid();
        Assert.Equal("SI-000001", invoiceRow.GetProperty("number").GetString());
        Assert.Empty((await Json(contact, $"{invoiceSources}?customer={fixture.Customer}")).EnumerateArray());
        var creditSources = fixture.Path + "/CreditMemo/customer-sources";
        Assert.Equal(invoiceId, Assert.Single((await Json(contact, $"{creditSources}?customer={fixture.Customer}&adjustment=Return"))
            .EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Empty((await Json(contact, $"{creditSources}?customer={otherBuyer}")).EnumerateArray());
        var invoiceSource = await Json(contact, fixture.Path + "/SalesInvoice/" + invoiceId + "/source-lines");
        var memo = Input(fixture, memoType) with { Date = order.Date, CustomerId = null, SourceDocumentId = invoiceId,
            AdjustmentKind = "Return", AdjustmentReason = "Partial return",
            Lines = [new(fixture.Item, fixture.Unit, "1", null, null, null, null,
                SourceLineId: invoiceSource.GetProperty("lines")[0].GetProperty("id").GetGuid())] };
        var memoRow = await CommitDocument(contact, fixture, memoType, memo, await DocPreview(contact, fixture, memoType, memo));
        Assert.Equal("CM-000001", memoRow.GetProperty("number").GetString());
        Assert.Equal(3, await Balance(contact, tenant));
        var issuedPath = fixture.Path + "/SalesInvoice/" + invoiceId;
        var creditMemoActions = (await Json(contact, issuedPath)).GetProperty("creditMemo");
        Assert.True(creditMemoActions.GetProperty("canCreate").GetBoolean());
        Assert.False(creditMemoActions.GetProperty("fullyCredited").GetBoolean());
        var delivered = await WaitForDocument(contact, issuedPath,
            row => row.GetProperty("electronicDelivery").GetString() == "AcceptedByProvider");
        var attempt = Assert.Single(delivered.GetProperty("delivery").EnumerateArray(),
            row => row.GetProperty("status").GetString() == "AcceptedByProvider");
        var issuedPdf = await contact.GetByteArrayAsync(issuedPath + "/pdf");
        Assert.Equal(Convert.ToHexString(SHA256.HashData(issuedPdf)), attempt.GetProperty("attachmentSha256").GetString());
        var mailReference = attempt.GetProperty("providerReference").GetString();
        using (var envelope = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_mail, "issued-documents", mailReference + ".json"))))
        {
            Assert.Equal(buyerEmail, envelope.RootElement.GetProperty("recipient").GetString());
            Assert.Equal(sender.SenderEmail, envelope.RootElement.GetProperty("sender").GetString());
            Assert.Equal(issuedPdf, envelope.RootElement.GetProperty("attachment").GetBytesFromBase64());
        }
        foreach (var (type, document) in new[] { (orderType, savedOrder), (invoiceType, invoiceRow), (memoType, memoRow) })
        {
            var registerPath = fixture.Path + "/" + type;
            var reported = Assert.Single((await Json(contact, registerPath + "/register")).GetProperty("items").EnumerateArray()).GetProperty("document");
            var id = document.GetProperty("id").GetGuid();
            Assert.Equal(id, reported.GetProperty("id").GetGuid());
            Assert.Equal(id, (await Json(contact, registerPath + "/" + id)).GetProperty("document").GetProperty("id").GetGuid());
            using var excel = await contact.GetAsync(registerPath + "/register?export=true&format=xlsx");
            Assert.Equal(HttpStatusCode.OK, excel.StatusCode);
            Assert.Equal(Modules.MasterData.MasterSpreadsheet.ExcelMediaType, excel.Content.Headers.ContentType?.MediaType);
            if (type == invoiceType)
            {
                using var workbook = new ZipArchive(await excel.Content.ReadAsStreamAsync());
                using var worksheet = workbook.GetEntry("xl/worksheets/sheet1.xml")!.Open();
                var sheet = XDocument.Load(worksheet);
                XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                Assert.Contains(sheet.Descendants(ns + "t"), cell => cell.Value == "Commercial discount");
                var discountCell = Assert.Single(sheet.Descendants(ns + "c"), cell => (string?)cell.Attribute("r") == "N2");
                Assert.Equal("10", discountCell.Element(ns + "v")?.Value);
            }
            using var edit = await Mutate(contact, registerPath + "/" + id, new { }, HttpMethod.Put);
            using var delete = await Mutate(contact, registerPath + "/" + id, method: HttpMethod.Delete);
            Assert.Contains(edit.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
            Assert.Contains(delete.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        }
        var auditPath = $"/api/workspace/{tenant}/companies/{company}/reports/audit?from={order.Date:yyyy-MM-dd}&through={order.Date:yyyy-MM-dd}";
        var navigation = $"/api/workspace/{tenant}/companies/{company}/activity/navigation";
        await Expect(Mutate(contact, navigation, new { section = "master-data/items", branchId = branch }), HttpStatusCode.NoContent);
        await Expect(Mutate(contact, navigation, new { section = "documents/SalesInvoice", documentId = invoiceId, branchId = branch }), HttpStatusCode.NoContent);
        await Expect(Mutate(contact, navigation, new { section = "documents/SalesInvoice", documentId = orderId, branchId = branch }), HttpStatusCode.NotFound);
        await Expect(Mutate(contact, navigation, new { section = "reports?foo=not-allowed", branchId = branch }), HttpStatusCode.BadRequest);
        var visits = (await Json(contact, auditPath + "&activity=navigation")).GetProperty("items").EnumerateArray().ToArray();
        Assert.Contains(visits, evt => evt.GetProperty("endpoint").GetString() == "/portal/client/master-data/items");
        Assert.Contains(visits, evt => evt.GetProperty("documentId").GetString() == invoiceId.ToString());
        Assert.All(visits, evt =>
        {
            Assert.Equal("Synthetic Contact", evt.GetProperty("actor").GetString());
            Assert.Equal(contactId, evt.GetProperty("actorId").GetGuid());
        });
        await Expect(Mutate(contact, "/api/auth/logout"), HttpStatusCode.NoContent);
        await Login(contact, email, _password);
        var sessions = (await Json(contact, auditPath + "&activity=session")).GetProperty("items").EnumerateArray().ToArray();
        var ownerSessions = sessions.Where(evt => evt.GetProperty("actorId").GetGuid() == contactId).ToArray();
        Assert.Contains(ownerSessions, evt => evt.GetProperty("action").GetString() == "UserSignedIn");
        Assert.Contains(ownerSessions, evt => evt.GetProperty("action").GetString() == "UserSignedOut");
        Assert.All(ownerSessions, evt => Assert.Equal("Synthetic Contact", evt.GetProperty("actor").GetString()));
        Assert.Contains(sessions, evt => evt.GetProperty("actorId").GetGuid() == operatorId &&
            evt.GetProperty("actor").GetString() == "Synthetic Company Operator");
        Assert.Contains(sessions, evt => evt.GetProperty("actorId").GetGuid() == removableId &&
            evt.GetProperty("actor").GetString() == "Synthetic Removable Operator");
        var audit = (await Json(contact, auditPath)).GetProperty("items").EnumerateArray().ToArray();
        Assert.Contains(audit, x => x.GetProperty("documentId").GetString() == memoRow.GetProperty("id").GetString());
        var memoNumber = memoRow.GetProperty("number").GetString();
        var accessEvents = (await Json(contact, auditPath + "&activity=access&q=" + memoNumber)).GetProperty("items").EnumerateArray().ToArray();
        Assert.Contains(accessEvents, x => x.GetProperty("documentNumber").GetString() == memoNumber &&
            x.GetProperty("method").GetString() == "GET" && x.GetProperty("statusCode").GetInt32() == 200);
        using var auditWorkbook = await contact.GetAsync(auditPath + "&export=true&all=true&page=2");
        Assert.Equal(Modules.MasterData.MasterSpreadsheet.ExcelMediaType, auditWorkbook.Content.Headers.ContentType?.MediaType);
        Assert.Equal("efiscal-company-audit.xlsx", auditWorkbook.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        using (var archive = new ZipArchive(await auditWorkbook.Content.ReadAsStreamAsync()))
        using (var sheet = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open())
            Assert.Contains(XDocument.Load(sheet).Descendants(), cell => cell.Value == "CM-000001");

        var birAccess = $"/api/vendor/companies/{tenant}/{company}/bir-access";
        var regulator = new { email = Email("manual-flow-regulator"), fullName = "Synthetic BIR reviewer", password = _password };
        var regulatorId = (await RequestJson(vendor, birAccess + "/identities", regulator)).GetProperty("userId").GetGuid();
        var assignment = await RequestJson(vendor, birAccess + "/grants", new
        {
            userId = regulatorId, categories = new[] { "company", "documents", "sales-orders", "delivery", "audit" }, canExport = true,
            reference = "Synthetic workflow review", startsAt = DateTimeOffset.UtcNow.AddMinutes(-1), expiresAt = DateTimeOffset.UtcNow.AddDays(1)
        });
        using var reader = Browser();
        await Expect(Mutate(reader, "/api/auth/bir/login", regulator), HttpStatusCode.NoContent);
        var scope = $"?grantId={assignment.GetProperty("id").GetGuid()}&subscriberId={tenant}&companyId={company}" +
            $"&rdo=001&from={order.Date:yyyy-MM-dd}&through={order.Date:yyyy-MM-dd}";
        var fiscal = (await Json(reader, "/api/bir/records/documents" + scope)).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, fiscal.Length);
        Assert.Contains(fiscal, row => row.GetProperty("id").GetGuid() == invoiceId);
        Assert.Equal(orderId, Assert.Single((await Json(reader, "/api/bir/records/sales-orders" + scope))
            .GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        await Expect(reader.GetAsync("/api/bir/records/documents" + scope.Replace("rdo=001", "rdo=009")), HttpStatusCode.NotFound);
        await Expect(Mutate(reader, fixture.Path + "/SalesInvoice/commit", new { }), HttpStatusCode.Forbidden);
        using var birWorkbook = await reader.GetAsync("/api/bir/records/audit" + scope + "&export=true&format=xlsx");
        Assert.Equal(Modules.MasterData.MasterSpreadsheet.ExcelMediaType, birWorkbook.Content.Headers.ContentType?.MediaType);
    }
}
