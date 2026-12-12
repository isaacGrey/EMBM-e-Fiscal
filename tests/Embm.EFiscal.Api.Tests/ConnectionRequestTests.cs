using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Billing;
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
    public async Task VendorReviewsConnectionRequestAndFundsClientWithoutCheckout()
    {
        var notificationDirectory = Path.Combine(_mail, "intake");
        using var manual = _app.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Billing:EnableSelfServiceCheckout"] = "false",
                ["Billing:EnableTestOffers"] = "true",
                ["ClientIntake:Mailbox"] = "intake@example.test",
                ["ClientIntake:DevelopmentMailbox"] = notificationDirectory,
                ["ClientIntake:PublicOrigin"] = "http://127.0.0.1:5173",
            })));
        using var contact = manual.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var vendor = await ConnectorVendor(TenantEndpoints.OnboardClients, VendorBillingEndpoints.Manage);
        using var ungranted = await ConnectorVendor();
        using var onboardingOnly = await ConnectorVendor(TenantEndpoints.OnboardClients);
        using var emailManager = await ConnectorVendor(OfficialEmail.Manage);
        using var mailSettings = manual.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        const string official = "/api/vendor/official-email";
        const string inbox = "/api/vendor/onboarding/requests";
        var email = Email("manual-client");
        var vendorEmail = (await Json(emailManager, "/api/auth/me")).GetProperty("email").GetString();
        await Expect(Mutate(mailSettings, "/api/auth/vendor/login", new { email = vendorEmail, password = _password }), HttpStatusCode.NoContent);
        await Expect(onboardingOnly.GetAsync(official), HttpStatusCode.Forbidden);
        await Expect(Mutate(onboardingOnly, official, new { email, expectedRevision = 0 }, HttpMethod.Put), HttpStatusCode.Forbidden);
        var existing = await Json(mailSettings, official);
        var revision = existing.GetProperty("revision").GetInt32();
        var officialAddress = Email("official");
        await Expect(Mutate(mailSettings, official, new { email = "Name <mail@example.test>", expectedRevision = revision }, HttpMethod.Put),
            HttpStatusCode.BadRequest);
        await Expect(Mutate(mailSettings, official, new { email = officialAddress, expectedRevision = revision }, HttpMethod.Put), HttpStatusCode.OK);
        await Expect(Mutate(mailSettings, official, new { email = Email("stale"), expectedRevision = revision }, HttpMethod.Put), HttpStatusCode.Conflict);
        using (var test = await Mutate(mailSettings, official + "/test"))
        {
            Assert.Equal(HttpStatusCode.OK, test.StatusCode);
            var testReference = (await test.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reference").GetGuid();
            using var testMail = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(notificationDirectory, $"official-email-test-{testReference:N}.json")));
            Assert.Equal(officialAddress, testMail.RootElement.GetProperty("recipient").GetString());
        }
        await Expect(Mutate(contact, "/api/auth/register", Registration(email)), HttpStatusCode.NotFound);
        var catalog = await Json(contact, "/api/billing/catalog");
        Assert.False(catalog.GetProperty("checkoutAvailable").GetBoolean());
        Assert.Empty(catalog.GetProperty("testOffers").EnumerateArray());
        var input = new { companyName = "Synthetic Intake Company", contactName = "Synthetic Contact", email,
            phone = "09000000000", connection = "AccountingSuite / 1C", notes = "Local intake test", contactConsent = true };
        await Expect(contact.PostAsJsonAsync("/api/connection-requests", input), HttpStatusCode.BadRequest);
        using var submitted = await Mutate(contact, "/api/connection-requests", input);
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        var reference = (await submitted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reference").GetGuid();
        var path = inbox + "/" + reference;
        var notifier = manual.Services.GetServices<IHostedService>().OfType<ConnectionRequestMailWorker>().Single();
        var mailPath = Path.Combine(notificationDirectory, $"connection-request-{reference:N}.json");
        for (var i = 0; i < 3 && !File.Exists(mailPath); i++) await notifier.DeliverNext(default);
        using var mail = JsonDocument.Parse(await File.ReadAllTextAsync(mailPath));
        Assert.Equal(officialAddress, mail.RootElement.GetProperty("recipient").GetString());
        Assert.DoesNotContain(email, mail.RootElement.GetProperty("body").GetString());

        await Expect(contact.GetAsync(inbox), HttpStatusCode.Unauthorized);
        await Expect(ungranted.GetAsync(inbox), HttpStatusCode.Forbidden);
        var row = (await Json(vendor, inbox)).GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == reference);
        Assert.Equal(email, row.GetProperty("email").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("subscriberId").ValueKind);
        await Expect(Mutate(vendor, path + "/prepare", new { userLimit = 3 }), HttpStatusCode.Conflict);
        await Expect(Mutate(vendor, path + "/contacted", method: HttpMethod.Put), HttpStatusCode.NoContent);
        var approval = new { userLimit = 3 };
        var tenant = (await RequestJson(vendor, path + "/prepare", approval)).GetProperty("subscriberId").GetGuid();
        Assert.Equal(tenant, (await RequestJson(vendor, path + "/prepare", approval)).GetProperty("subscriberId").GetGuid());
        await Db(async db =>
        {
            Assert.False(await db.SubscriberSubscriptions.AnyAsync(x => x.SubscriberId == tenant));
            Assert.True(await db.CreditWallets.AnyAsync(x => x.SubscriberId == tenant));
            Assert.False(await db.Companies.AnyAsync(x => x.SubscriberId == tenant));
        });

        var create = $"/api/vendor/onboarding/{tenant}/companies";
        using var created = await Mutate(vendor, create, Form("MANUAL"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var company = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await Expect(Mutate(vendor, create, Form("OTHER")), HttpStatusCode.Conflict);
        var invite = $"{create}/{company}/invitations";
        await Expect(Mutate(vendor, invite, new { email = Email("unapproved"), roleId = "owner" }), HttpStatusCode.NotFound);
        await Expect(Mutate(vendor, invite, new { email, roleId = "owner" }), HttpStatusCode.Accepted);
        var registration = new InvitationRegistration(Mail(email, "Your eFiscal invitation"), "Synthetic Contact",
            input.phone, _password, _password, true, true);
        await Expect(Mutate(contact, "/api/invitations/register", registration), HttpStatusCode.NoContent);
        await Login(contact, email, _password);
        await Expect(contact.GetAsync(inbox), HttpStatusCode.Forbidden);
        await Expect(contact.GetAsync(official), HttpStatusCode.Forbidden);
        await Expect(Mutate(contact, "/api/billing/checkout", new { }), HttpStatusCode.NotFound);
        var credits = $"/api/billing/subscribers/{tenant}/summary";
        var wallet = (await Json(contact, credits)).GetProperty("wallet");
        Assert.Equal(0, wallet.GetProperty("available").GetInt64());

        var adjustment = $"/api/vendor/billing/wallets/{tenant}/adjustments";
        var grant = new WalletAdjustment(5, "manual-test", "Synthetic credit allocation");
        await Expect(Mutate(contact, adjustment, grant), HttpStatusCode.Forbidden);
        await Expect(Mutate(onboardingOnly, adjustment, grant), HttpStatusCode.Forbidden);
        await Expect(Mutate(vendor, adjustment, grant), HttpStatusCode.NoContent);
        await Expect(Mutate(vendor, adjustment, grant), HttpStatusCode.NoContent);
        Assert.Equal(5, (await Json(contact, credits)).GetProperty("wallet").GetProperty("available").GetInt64());
        Assert.Single((await Json(contact, $"/api/workspace/{tenant}/companies")).GetProperty("companies").EnumerateArray());
    }
}
