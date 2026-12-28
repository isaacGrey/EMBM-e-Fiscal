using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.CompanyConfiguration;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.Identity;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EFISCAL_TEST_DB")))
            Skip = "Set EFISCAL_TEST_DB to a dedicated loopback efiscal_test PostgreSQL database.";
    }
}

public sealed partial class IdentityTenantTests : IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> _host = new();
    private WebApplicationFactory<Program> _app = null!;
    private readonly string _mail = Path.Combine(Path.GetTempPath(), "efiscal-test-mail", Guid.NewGuid().ToString("N"));
    private readonly string _password = Guid.NewGuid().ToString("N");
    private string _database = "";
    private CompanySmtpSubmission? _smtpSubmission;

    public async Task InitializeAsync()
    {
        _database = Environment.GetEnvironmentVariable("EFISCAL_TEST_DB")!;
        var settings = new NpgsqlConnectionStringBuilder(_database);
        Assert.Contains(settings.Host, new[] { "localhost", "::1", "127.0.0.1" });
        Assert.Equal("efiscal_test", settings.Database);
        _app = Host("Development");
        await Db(async db =>
        {
            await db.Database.MigrateAsync();
            if (!await db.RdoReferences.AnyAsync(x => x.Code == "001"))
            {
                db.RdoReferences.AddRange(new RdoReference { Code = "001", Name = "Fictional Test Office A", Active = true, DevelopmentFixture = true, Source = "Test" },
                    new RdoReference { Code = "009", Name = "Fictional Test Office B", Active = true, DevelopmentFixture = true, Source = "Test" });
                await db.SaveChangesAsync();
            }
        });
    }

    public async Task DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
        await _host.DisposeAsync();
    }

    [PostgresFact]
    public async Task RegistrationVerificationRecoveryAndRevocableSessions()
    {
        using var browser = Browser();
        var email = Email("identity");
        var registration = Registration(email);
        await Expect(browser.PostAsJsonAsync("/api/auth/register", registration), HttpStatusCode.BadRequest); // Missing CSRF.
        await Expect(Mutate(browser, "/api/auth/register", registration with { BusinessName = null }), HttpStatusCode.BadRequest);
        await Expect(Mutate(browser, "/api/auth/register", registration), HttpStatusCode.Accepted);
        var expired = Mail(email, "Verify your email");
        await Expect(Mutate(browser, "/api/auth/register", registration with { Email = email.ToUpperInvariant() }), HttpStatusCode.Accepted);
        var userId = Guid.Empty;
        await Db(async db =>
        {
            var row = await db.UserIdentities.SingleAsync(x => x.NormalizedEmail == email.ToUpperInvariant());
            userId = row.UserId;
            Assert.NotEqual(_password, row.PasswordHash);
            Assert.Equal(0, await db.SubscriberMemberships.CountAsync(m => m.UserId == row.UserId));
            await db.IdentityTokens.Where(x => x.UserId == userId).ExecuteUpdateAsync(p => p.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        });
        await Expect(Mutate(browser, "/api/auth/verify-email", new { token = expired }), HttpStatusCode.BadRequest);
        await Expect(Mutate(browser, "/api/auth/login", new { email, password = _password }), HttpStatusCode.Forbidden);
        await Expect(Mutate(browser, "/api/auth/resend-verification", new { email }), HttpStatusCode.Accepted);
        var verify = Mail(email, "Verify your email");
        Assert.NotEqual(expired, verify);
        await Expect(Mutate(browser, "/api/auth/verify-email", new { token = verify }), HttpStatusCode.NoContent);
        await Expect(Mutate(browser, "/api/auth/verify-email", new { token = verify }), HttpStatusCode.BadRequest);

        for (var i = 0; i < 5; i++) await Expect(Mutate(browser, "/api/auth/login", new { email, password = "Invalid password" }), HttpStatusCode.Unauthorized);
        await Expect(Mutate(browser, "/api/auth/login", new { email, password = _password }), HttpStatusCode.Unauthorized);
        await Db(async db => Assert.True((await db.UserIdentities.FindAsync(userId))!.LockedUntil > DateTimeOffset.UtcNow));

        var initialMailCount = Directory.GetFiles(_mail, "*.json").Length;
        var unknown = Email("unknown");
        await Expect(Mutate(browser, "/api/auth/forgot-password", new { email = unknown }), HttpStatusCode.Accepted);
        Assert.Equal(initialMailCount, Directory.GetFiles(_mail, "*.json").Length);
        await Expect(Mutate(browser, "/api/auth/forgot-password", new { email }), HttpStatusCode.Accepted);
        Assert.Equal(initialMailCount + 1, Directory.GetFiles(_mail, "*.json").Length);
        var currentCode = RecoveryCode(email);
        var wrong = currentCode == "00000000" ? "00000001" : "00000000";
        for (var attempt = 0; attempt < 5; attempt++)
            await Expect(Mutate(browser, "/api/auth/verify-reset-code", new { email, code = wrong }), HttpStatusCode.BadRequest);
        await Expect(Mutate(browser, "/api/auth/verify-reset-code", new { email, code = currentCode }), HttpStatusCode.BadRequest);
        await Db(async db => await db.IdentityTokens.Where(x => x.UserId == userId && x.Purpose == TokenPurpose.RecoveryCode)
            .ExecuteUpdateAsync(change => change.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1))));
        await Expect(Mutate(browser, "/api/auth/forgot-password", new { email }), HttpStatusCode.Accepted);
        var reset = RecoveryCode(email);
        await Expect(Mutate(browser, "/api/auth/verify-reset-code", new { email = Email("other"), code = reset }), HttpStatusCode.BadRequest);
        await Db(async db => await db.IdentityTokens.Where(x => x.UserId == userId && x.Purpose == TokenPurpose.RecoveryCode)
            .ExecuteUpdateAsync(change => change.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1))));
        await Expect(Mutate(browser, "/api/auth/reset-password", new { token = reset, password = _password, confirmation = _password }), HttpStatusCode.BadRequest);
        await Expect(Mutate(browser, "/api/auth/forgot-password", new { email }), HttpStatusCode.Accepted);
        await Expect(Mutate(browser, "/api/auth/verify-reset-code", new { email, code = reset }), HttpStatusCode.BadRequest);
        var firstPassword = Guid.NewGuid().ToString("N");
        await Expect(Mutate(browser, "/api/auth/reset-password", new { token = await VerifyRecovery(browser, email), password = firstPassword, confirmation = firstPassword }), HttpStatusCode.NoContent);

        using var login = await Mutate(browser, "/api/auth/login", new { email, password = firstPassword, rememberMe = true });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var remembered = Microsoft.Net.Http.Headers.SetCookieHeaderValue.Parse(Assert.Single(login.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("efiscal-dev-session=", StringComparison.Ordinal)));
        Assert.True(remembered.HttpOnly);
        Assert.NotNull(remembered.Expires);
        Assert.InRange(remembered.Expires.Value, DateTimeOffset.UtcNow.AddDays(7).AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(7));
        using var reopenedBrowser = _app.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        reopenedBrowser.DefaultRequestHeaders.Add("Cookie", $"{remembered.Name}={remembered.Value}");
        await Expect(reopenedBrowser.GetAsync("/api/auth/me"), HttpStatusCode.OK);
        var me = await Json(browser, "/api/auth/me");
        Assert.Equal("Verified", me.GetProperty("status").GetString());
        Assert.Equal("business", me.GetProperty("pending").GetProperty("planId").GetString());
        Assert.DoesNotContain("hash", me.GetRawText(), StringComparison.OrdinalIgnoreCase);
        var workspace = await Json(browser, "/api/workspace");
        Assert.Equal("PendingPayment", workspace.GetProperty("pending").GetProperty("status").GetString());
        Assert.Empty(workspace.GetProperty("subscribers").EnumerateArray());
        await Expect(Mutate(browser, $"/api/workspace/{Guid.NewGuid()}/companies", Form("WAIT")), HttpStatusCode.NotFound);

        using var secondBrowser = Browser();
        await Expect(Mutate(secondBrowser, "/api/auth/login", new { email, password = "Invalid password" }), HttpStatusCode.Unauthorized);
        await Expect(browser.GetAsync("/api/auth/me"), HttpStatusCode.OK);
        using var ordinaryLogin = await Mutate(secondBrowser, "/api/auth/login", new { email, password = firstPassword, rememberMe = false });
        Assert.Equal(HttpStatusCode.NoContent, ordinaryLogin.StatusCode);
        var ordinary = Microsoft.Net.Http.Headers.SetCookieHeaderValue.Parse(Assert.Single(ordinaryLogin.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("efiscal-dev-session=", StringComparison.Ordinal)));
        Assert.Null(ordinary.Expires);
        Assert.Null(ordinary.MaxAge);
        await Expect(reopenedBrowser.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);
        await Expect(browser.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);
        await Expect(secondBrowser.GetAsync("/api/auth/me"), HttpStatusCode.OK);
        await Db(async db => Assert.Equal(1, await db.Sessions.CountAsync(x => x.UserId == userId && x.RevokedAt == null)));
        await Expect(Mutate(secondBrowser, "/api/auth/logout"), HttpStatusCode.NoContent);
        await Expect(browser.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);
        await Login(browser, email, firstPassword);

        await Db(async db => await db.IdentityTokens.Where(x => x.UserId == userId && x.Purpose == TokenPurpose.RecoveryCode)
            .ExecuteUpdateAsync(change => change.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1))));
        using var recovery = Browser();
        await Expect(Mutate(recovery, "/api/auth/forgot-password", new { email }), HttpStatusCode.Accepted);
        var newPassword = Guid.NewGuid().ToString("N");
        await Expect(Mutate(recovery, "/api/auth/reset-password", new { token = await VerifyRecovery(recovery, email), password = newPassword, confirmation = newPassword }), HttpStatusCode.NoContent);
        await Expect(browser.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);
        await Login(browser, email, newPassword);
        await Expect(Mutate(browser, "/api/auth/logout"), HttpStatusCode.NoContent);
        await Expect(browser.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);
        await Login(browser, email, newPassword);
        await Db(async db => await db.Sessions.Where(x => x.UserId == userId && x.RevokedAt == null)
            .ExecuteUpdateAsync(change => change.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1))));
        await Expect(browser.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);
    }

    [PostgresFact]
    public async Task CompanyBranchAndInvitationWritesAreScopedByTenantAndRole()
    {
        using var owner = Browser();
        using var other = Browser();
        var (tenant, ownerId, email) = await SeedSubscriber();
        var (otherTenant, _, otherEmail) = await SeedSubscriber();
        await Login(owner, email, _password);
        await Login(other, otherEmail, _password);
        using var vendorWithoutOnboarding = await ConnectorVendor();
        await Expect(Mutate(vendorWithoutOnboarding, $"/api/vendor/onboarding/{tenant}/companies", Form("DENIED")), HttpStatusCode.Forbidden);
        await Expect(Mutate(owner, $"/api/vendor/onboarding/{tenant}/companies", Form("DENIED")), HttpStatusCode.Forbidden);
        await Expect(Mutate(owner, $"/api/workspace/{tenant}/companies", Form("DENIED")), HttpStatusCode.NotFound);
        Assert.False((await Json(owner, $"/api/workspace/{tenant}/companies")).GetProperty("canAddCompany").GetBoolean());
        await Expect(Mutate(other, $"/api/workspace/{tenant}", new { name = "Foreign Edit" }, HttpMethod.Put), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, $"/api/workspace/{tenant}", new { name = "Updated Synthetic Subscriber" }, HttpMethod.Put), HttpStatusCode.NoContent);
        Assert.Equal("Updated Synthetic Subscriber", (await Json(owner, $"/api/workspace/{tenant}")).GetProperty("name").GetString());
        var company = await CreateCompany(owner, tenant, "MNL", hasBranches: false);
        var secondCompany = await CreateCompany(owner, tenant, "CEB");
        var outsider = await CreateCompany(other, otherTenant, "OTH");
        var companyListPath = $"/api/workspace/{tenant}/companies";
        Assert.All((await Json(owner, companyListPath)).GetProperty("companies").EnumerateArray(),
            row => Assert.False(row.GetProperty("hasBranches").GetBoolean()));
        var ownerPath = $"/api/workspace/{tenant}/companies/{company}";
        var foreignPath = $"/api/workspace/{otherTenant}/companies/{outsider}";
        await Expect(owner.GetAsync(foreignPath), HttpStatusCode.NotFound);
        await Expect(other.GetAsync(ownerPath), HttpStatusCode.NotFound);
        await Expect(other.GetAsync($"/api/workspace/{tenant}/team"), HttpStatusCode.NotFound);
        await Expect(Mutate(other, ownerPath, Form("EDIT").Company, HttpMethod.Put), HttpStatusCode.NotFound);
        await Expect(Mutate(other, ownerPath + "/taxpayer", Form("EDIT").Taxpayer, HttpMethod.Put), HttpStatusCode.NotFound);
        await Expect(Mutate(other, ownerPath + "/branches", Branch("SEC")), HttpStatusCode.NotFound);
        await Expect(Mutate(other, $"/api/workspace/{tenant}/team/invitations", new { email = Email("bad"), roleId = "readonly", companyIds = new[] { company } }), HttpStatusCode.NotFound);

        using var provisioningVendor = await ConnectorVendor(TenantEndpoints.OnboardClients);
        var vendorPath = $"/api/vendor/onboarding/{tenant}/companies/{company}";
        await Expect(Mutate(vendorWithoutOnboarding, vendorPath, method: HttpMethod.Delete), HttpStatusCode.Forbidden);
        await Expect(Mutate(provisioningVendor, vendorPath, method: HttpMethod.Delete), HttpStatusCode.NoContent);
        Assert.False((await Json(owner, ownerPath + "/documents/SalesOrder/options")).GetProperty("canCommit").GetBoolean());
        await Expect(owner.GetAsync(ownerPath), HttpStatusCode.OK);
        var archived = (await Json(provisioningVendor, "/api/vendor/monitoring/companies?deleted=true&q=MNL")).GetProperty("items");
        Assert.Contains(archived.EnumerateArray(), x => x.GetProperty("id").GetGuid() == company);
        await Expect(Mutate(provisioningVendor, vendorPath + "/restore"), HttpStatusCode.NoContent);
        Assert.True((await Json(owner, ownerPath + "/documents/SalesOrder/options")).GetProperty("canCommit").GetBoolean());
        await Expect(Mutate(owner, ownerPath + "/branches", Branch("SUB")), HttpStatusCode.NotFound);
        using var branchResponse = await Mutate(provisioningVendor, vendorPath + "/branches", Branch("SUB"));
        Assert.Equal(HttpStatusCode.Created, branchResponse.StatusCode);
        var companies = (await Json(owner, companyListPath)).GetProperty("companies").EnumerateArray();
        Assert.Equal(company, Assert.Single(companies, row => row.GetProperty("hasBranches").GetBoolean()).GetProperty("id").GetGuid());
        var branch = (await branchResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await Expect(other.GetAsync(ownerPath + "/branches/" + branch), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, $"/api/workspace/{tenant}/context", new { companyId = secondCompany, branchId = branch }), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, $"/api/workspace/{tenant}/context", new { companyId = company, branchId = branch }), HttpStatusCode.NoContent);
        Assert.Equal(branch, (await Json(owner, "/api/workspace")).GetProperty("active").GetProperty("branchId").GetGuid());
        var tax = Form("MNL").Taxpayer with { RdoCode = "009", EffectiveFrom = ManilaToday() };
        await Expect(Mutate(owner, ownerPath + "/taxpayer", tax, HttpMethod.Put), HttpStatusCode.NotFound);
        await Expect(Mutate(provisioningVendor, vendorPath + "/taxpayer", tax, HttpMethod.Put), HttpStatusCode.NoContent);
        var details = await Json(owner, ownerPath);
        Assert.Equal("NotVerified", details.GetProperty("taxpayer").GetProperty("verificationStatus").GetString());
        Assert.Equal("Disabled", details.GetProperty("taxpayer").GetProperty("issuanceStatus").GetString());
        Assert.Contains(details.GetProperty("assignments").EnumerateArray(), x => x.GetProperty("code").GetString() == "001" &&
            x.GetProperty("effectiveUntil").ValueKind == JsonValueKind.String);

        var invitePath = $"/api/workspace/{tenant}/team/invitations";
        var invited = Email("invited");
        await Expect(Mutate(owner, invitePath, new { email = invited, roleId = "owner", companyIds = new[] { company } }), HttpStatusCode.Forbidden);
        await Expect(Mutate(owner, invitePath, new { email = invited, roleId = "readonly", companyIds = new[] { outsider } }), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, invitePath, new { email = invited, roleId = "company-admin", companyIds = new[] { company } }), HttpStatusCode.Accepted);
        await Db(async db => await db.Invitations.Where(x => x.Email == invited).ExecuteUpdateAsync(change => change.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1))));
        using var member = Browser();
        var signup = new InvitationRegistration(Mail(invited, "Your eFiscal invitation"), "Test Member", "09000000000", _password, _password, true, true);
        await Expect(Mutate(member, "/api/invitations/register", signup), HttpStatusCode.BadRequest);
        await Expect(Mutate(owner, invitePath, new { email = invited, roleId = "company-admin", companyIds = new[] { company } }), HttpStatusCode.Accepted);
        signup = signup with { Token = Mail(invited, "Your eFiscal invitation") };
        await Expect(Mutate(other, "/api/invitations/accept", new { signup.Token }), HttpStatusCode.BadRequest);
        await Expect(Mutate(member, "/api/invitations/register", signup), HttpStatusCode.NoContent);
        await Expect(Mutate(member, "/api/invitations/register", signup), HttpStatusCode.BadRequest);
        await Login(member, invited, _password);
        await Expect(member.GetAsync(ownerPath), HttpStatusCode.OK);
        await Expect(member.GetAsync($"/api/workspace/{tenant}/companies/{secondCompany}"), HttpStatusCode.NotFound);
        var list = (await Json(member, $"/api/workspace/{tenant}/companies")).GetProperty("companies");
        Assert.Equal(company, Assert.Single(list.EnumerateArray()).GetProperty("id").GetGuid());
        await Expect(Mutate(member, invitePath, new { email = Email("escalation"), roleId = "company-admin", companyIds = new[] { company } }), HttpStatusCode.Forbidden);
        await Expect(Mutate(member, invitePath, new { email = Email("escalation"), roleId = "readonly", companyIds = new[] { secondCompany } }), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, $"/api/workspace/{tenant}/team/members/{ownerId}", method: HttpMethod.Delete), HttpStatusCode.Conflict);

        var memberId = (await Json(member, "/api/auth/me")).GetProperty("id").GetGuid();
        var edit = new { roleId = "readonly", companyIds = new[] { secondCompany } };
        var membershipPath = $"/api/workspace/{tenant}/team/members/{memberId}";
        await Expect(Mutate(owner, membershipPath, edit, HttpMethod.Put), HttpStatusCode.Conflict);
        await Expect(Mutate(owner, membershipPath, method: HttpMethod.Delete), HttpStatusCode.Conflict);
        await Db(async db =>
        {
            var backup = NewIdentity(Email("backup-admin"));
            db.AddRange(backup, new SubscriberMembership { SubscriberId = tenant, UserId = backup.Id, RoleId = Permissions.Administrator },
                new CompanyMembership { SubscriberId = tenant, CompanyId = company, UserId = backup.Id });
            await db.SaveChangesAsync();
        });
        await Expect(Mutate(owner, membershipPath, edit, HttpMethod.Put), HttpStatusCode.NoContent);
        await Expect(member.GetAsync(ownerPath), HttpStatusCode.NotFound);
        await Expect(Mutate(member, invitePath, new { email = Email("readonly"), roleId = "readonly", companyIds = new[] { secondCompany } }), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, $"/api/workspace/{tenant}/team/members/{memberId}", method: HttpMethod.Delete), HttpStatusCode.NoContent);
        await Expect(member.GetAsync($"/api/workspace/{tenant}/companies/{secondCompany}"), HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task CompanyTeamDelegatesSuspensionWithoutRemovingOtherCompanyAccess()
    {
        using var owner = Browser();
        using var admin = Browser();
        using var staff = Browser();
        var (tenant, _, ownerEmail) = await SeedSubscriber();
        await Login(owner, ownerEmail, _password);
        var first = await CreateCompany(owner, tenant, "TEAM1");
        var second = await CreateCompany(owner, tenant, "TEAM2");
        var administrator = NewIdentity(Email("scope-admin"));
        var member = NewIdentity(Email("scope-member"));
        await Db(async db =>
        {
            db.AddRange(administrator, member,
                new SubscriberMembership { SubscriberId = tenant, UserId = administrator.Id, RoleId = Permissions.Administrator },
                new SubscriberMembership { SubscriberId = tenant, UserId = member.Id, RoleId = "encoder" },
                new CompanyMembership { SubscriberId = tenant, CompanyId = first, UserId = administrator.Id },
                new CompanyMembership { SubscriberId = tenant, CompanyId = first, UserId = member.Id },
                new CompanyMembership { SubscriberId = tenant, CompanyId = second, UserId = member.Id });
            await db.SaveChangesAsync();
        });
        await Login(admin, administrator.Identity.Email, _password);
        await Login(staff, member.Identity.Email, _password);
        var workspace = $"/api/workspace/{tenant}";
        var firstCompany = workspace + "/companies/" + first;
        var secondCompany = workspace + "/companies/" + second;
        var memberStatus = $"/team/members/{member.Id}/status";
        var suspend = new { suspended = true };
        Assert.Equal(2, (await Json(admin, firstCompany + "/team")).GetProperty("members").GetArrayLength());
        await Expect(admin.GetAsync(secondCompany + "/team"), HttpStatusCode.NotFound);
        await Expect(staff.GetAsync(firstCompany + "/team"), HttpStatusCode.NotFound);
        await Expect(Mutate(admin, secondCompany + memberStatus, suspend, HttpMethod.Put), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, firstCompany + $"/team/members/{administrator.Id}/status", suspend, HttpMethod.Put), HttpStatusCode.Conflict);
        await Expect(Mutate(staff, workspace + "/context", new { companyId = first }), HttpStatusCode.NoContent);
        await Expect(Mutate(admin, firstCompany + memberStatus, suspend, HttpMethod.Put), HttpStatusCode.NoContent);
        await Expect(Mutate(admin, firstCompany + memberStatus, suspend, HttpMethod.Put), HttpStatusCode.NoContent);
        Assert.Equal(second, (await Json(staff, "/api/workspace")).GetProperty("active").GetProperty("companyId").GetGuid());
        await Expect(staff.GetAsync(firstCompany), HttpStatusCode.NotFound);
        await Expect(staff.GetAsync(secondCompany), HttpStatusCode.OK);
        await Expect(Mutate(staff, workspace + "/context", new { companyId = first }), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, workspace + $"/team/members/{member.Id}", new { roleId = "encoder", companyIds = new[] { first, second } },
            HttpMethod.Put), HttpStatusCode.NoContent);
        await Expect(staff.GetAsync(firstCompany), HttpStatusCode.NotFound);
        await Expect(Mutate(admin, firstCompany + memberStatus, new { suspended = false }, HttpMethod.Put), HttpStatusCode.NoContent);
        await Expect(staff.GetAsync(firstCompany), HttpStatusCode.OK);
        await Db(async db =>
        {
            Assert.Equal(2, await db.SecurityAudits.CountAsync(x => x.CompanyId == first && x.TargetId == member.Id));
        });
    }

    [PostgresFact]
    public async Task VendorInvitesClientAdministratorAndBrandingStaysCompanyScoped()
    {
        using var owner = Browser();
        using var invited = Browser();
        using var vendor = await ConnectorVendor(TenantEndpoints.OnboardClients);
        using var ungranted = await ConnectorVendor();
        var (tenant, _, ownerEmail) = await SeedSubscriber();
        await Login(owner, ownerEmail, _password);
        var company = await CreateCompany(owner, tenant, "SETUP");
        var sibling = await CreateCompany(owner, tenant, "OTHER");
        var path = $"/api/vendor/onboarding/{tenant}/companies/{company}/invitations";
        var siblingInvitations = $"/api/vendor/onboarding/{tenant}/companies/{sibling}/invitations";
        var email = Email("setup-admin");
        var vendorPermissions = (await Json(vendor, "/api/auth/me")).GetProperty("vendor").GetProperty("permissions").EnumerateArray();
        Assert.Contains(vendorPermissions, permission => permission.GetString() == TenantEndpoints.OnboardClients);
        Assert.Equal(JsonValueKind.Null, (await Json(owner, "/api/auth/me")).GetProperty("vendor").ValueKind);
        await Expect(owner.GetAsync(path), HttpStatusCode.Forbidden);
        await Expect(ungranted.GetAsync(path), HttpStatusCode.Forbidden);
        await Expect(Mutate(owner, path, new { email }), HttpStatusCode.Forbidden);
        await Expect(Mutate(ungranted, path, new { email }), HttpStatusCode.Forbidden);
        await Expect(Mutate(vendor, path, new { email }), HttpStatusCode.Accepted);
        var invitation = Assert.Single((await Json(vendor, path)).GetProperty("invitations").EnumerateArray());
        Assert.Equal("Pending", invitation.GetProperty("status").GetString());
        Assert.Equal(email, invitation.GetProperty("email").GetString());
        Assert.False(invitation.TryGetProperty("digest", out _));
        Assert.Empty((await Json(vendor, siblingInvitations)).GetProperty("invitations").EnumerateArray());
        var registration = new InvitationRegistration(Mail(email, "Your eFiscal invitation"), "Company Administrator", "09000000000",
            _password, _password, true, true);
        await Expect(Mutate(invited, "/api/invitations/register", registration), HttpStatusCode.NoContent);
        var accepted = Assert.Single((await Json(vendor, path)).GetProperty("invitations").EnumerateArray());
        Assert.Equal("Accepted", accepted.GetProperty("status").GetString());
        await Login(invited, email, _password);
        var companyPath = $"/api/workspace/{tenant}/companies/{company}";
        var siblingPath = $"/api/workspace/{tenant}/companies/{sibling}";
        await Expect(Mutate(invited, siblingPath + "/branding", new CompanyBrandingInput(null), HttpMethod.Put), HttpStatusCode.NotFound);
        var vendorCompanyPath = $"/api/vendor/onboarding/{tenant}/companies/{company}";
        await Expect(Mutate(vendor, vendorCompanyPath + "/branding", new CompanyBrandingInput("https://example.test/logo.png"), HttpMethod.Put),
            HttpStatusCode.BadRequest);
        const string pixel = SampleCompanyLogo;
        await Expect(Mutate(invited, companyPath + "/branding", new CompanyBrandingInput(pixel), HttpMethod.Put), HttpStatusCode.NotFound);
        await Expect(Mutate(vendor, vendorCompanyPath + "/branding", new CompanyBrandingInput(pixel), HttpMethod.Put), HttpStatusCode.NoContent);
        Assert.Equal(pixel, (await Json(invited, companyPath)).GetProperty("company").GetProperty("logo").GetString());
        Assert.Equal(JsonValueKind.Null, (await Json(owner, siblingPath)).GetProperty("company").GetProperty("logo").ValueKind);
    }

    [PostgresFact]
    public async Task VendorOnboardingPinsNumberingAndScopesClientOperatorImports()
    {
        using var owner = Browser();
        using var client = Browser();
        using var vendor = await ConnectorVendor(TenantEndpoints.OnboardClients);
        var (tenant, _, email) = await SeedSubscriber();
        await Login(owner, email, _password);
        var create = $"/api/vendor/onboarding/{tenant}/companies";
        var numbering = new[] { new FirstDocumentSeries("SalesInvoice", "SI-", 6, 51, ManilaToday()),
            new FirstDocumentSeries("CreditMemo", "CM-", 6, 1, ManilaToday()), new FirstDocumentSeries("SalesOrder", "SO-", 6, 1, ManilaToday()) };
        var input = Form("VENDOR-SETUP") with { Logo = SampleCompanyLogo, Numbering = numbering, HasBranches = true };
        await Expect(Mutate(vendor, create, input with { Numbering = [numbering[0]] }), HttpStatusCode.BadRequest);
        await Expect(Mutate(vendor, create, input with { HasBranches = false, Branch = Branch("ANNEX") }), HttpStatusCode.BadRequest);
        using var created = await Mutate(vendor, create, input);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var company = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var second = await CreateCompany(owner, tenant, "VENDOR-SECOND");
        var prefix = $"/api/workspace/{tenant}/companies/{company}";
        var companies = (await Json(owner, $"/api/workspace/{tenant}/companies")).GetProperty("companies").EnumerateArray();
        Assert.Equal(company, Assert.Single(companies, row => row.GetProperty("hasBranches").GetBoolean()).GetProperty("id").GetGuid());
        Assert.Equal("HeadOffice", Assert.Single((await Json(owner, prefix + "/branches")).EnumerateArray()).GetProperty("type").GetString());
        Assert.Equal(SampleCompanyLogo, (await Json(owner, prefix)).GetProperty("company").GetProperty("logo").GetString());
        var series = (await Json(owner, prefix + "/documents/numbering")).GetProperty("series").EnumerateArray();
        Assert.Contains(series, x => x.GetProperty("type").GetString() == "SalesInvoice" && x.GetProperty("nextNumber").GetInt64() == 51);

        var operatorEmail = Email("operator");
        var invite = $"{create}/{company}/invitations";
        await Expect(Mutate(vendor, invite, new { email = operatorEmail, roleId = "owner" }), HttpStatusCode.BadRequest);
        await Expect(Mutate(vendor, invite, new { email = operatorEmail, roleId = Permissions.ClientOperator }), HttpStatusCode.Accepted);
        await Expect(Mutate(client, "/api/invitations/register", new InvitationRegistration(Mail(operatorEmail, "Your eFiscal invitation"),
            "Company operator", "09000000000", _password, _password, true, true)), HttpStatusCode.NoContent);
        await Login(client, operatorEmail, _password);
        var path = MasterPath(tenant, company);
        var other = MasterPath(tenant, second);
        await Expect(client.GetAsync(prefix + "/configuration/sender"), HttpStatusCode.NotFound);
        await Expect(client.GetAsync(other + "/accounts"), HttpStatusCode.NotFound);
        await Expect(Mutate(client, path + "/tax-groups", new { }), HttpStatusCode.NotFound);
        var csv = "code,name,accountType\n4100,Service income,Revenue\n"u8.ToArray();
        var preview = await Upload(client, path + "/accounts/import/preview", "accounts.csv", csv);
        var token = preview.GetProperty("previewToken").GetString();
        await Expect(UploadResponse(client, other + "/accounts/import/confirm", "accounts.csv", csv, token), HttpStatusCode.NotFound);
        await Upload(client, path + "/accounts/import/confirm", "accounts.csv", csv, token);
        Assert.Single((await Json(client, path + "/accounts")).GetProperty("items").EnumerateArray());
        var operators = $"{create}/{second}/operators";
        var candidate = Assert.Single((await Json(vendor, operators)).GetProperty("members").EnumerateArray());
        var id = candidate.GetProperty("id").GetGuid();
        Assert.False(candidate.GetProperty("assigned").GetBoolean());
        var directory = $"{create}/{second}/users";
        Assert.Contains((await Json(vendor, directory)).GetProperty("members").EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == id && !row.GetProperty("assigned").GetBoolean());
        await Expect(Mutate(client, operators + "/" + id, new { suspended = false }, HttpMethod.Put), HttpStatusCode.Forbidden);
        await Expect(Mutate(vendor, operators + "/" + id, new { suspended = false }, HttpMethod.Put), HttpStatusCode.NoContent);
        Assert.Empty((await Json(client, other + "/accounts")).GetProperty("items").EnumerateArray());
        await Expect(Mutate(vendor, operators + "/" + id, new { suspended = true }, HttpMethod.Put), HttpStatusCode.NoContent);
        await Expect(client.GetAsync(other + "/accounts"), HttpStatusCode.NotFound);
        Assert.Single((await Json(client, path + "/accounts")).GetProperty("items").EnumerateArray());
    }

    [PostgresFact]
    public async Task ProductionRejectsLocalIdentitiesAndRegulatorAccess()
    {
        var (_, _, email) = await SeedSubscriber();
        var vendor = Email("vendor");
        await Db(async db =>
        {
            var id = NewIdentity(vendor);
            id.Kind = IdentityKind.Vendor;
            db.Users.Add(id);
            await db.SaveChangesAsync();
        });
        using var development = Browser();
        await Expect(development.PostAsJsonAsync("/api/auth/bir/login", new { email, password = _password, rdo = "001" }), HttpStatusCode.BadRequest);
        await Expect(Mutate(development, "/api/auth/vendor/login", new { email = vendor, password = _password }), HttpStatusCode.NoContent);
        await Expect(development.GetAsync("/api/workspace"), HttpStatusCode.Forbidden);
        using var production = Host("Production");
        using var isolated = production.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Expect(Mutate(isolated, "/api/auth/login", new { email, password = _password }), HttpStatusCode.Unauthorized);
        await Expect(Mutate(isolated, "/api/auth/vendor/login", new { email = vendor, password = _password }), HttpStatusCode.Forbidden);
        await Expect(isolated.PostAsJsonAsync("/api/auth/bir/login", new { email, password = _password }), HttpStatusCode.Forbidden);
        await Expect(Mutate(isolated, "/api/auth/register", Registration(Email("production"))), HttpStatusCode.NotFound);
        var companyPath = $"/api/workspace/{Guid.NewGuid()}/companies/{Guid.NewGuid()}";
        await Expect(Mutate(isolated, companyPath + "/configuration/sender/test", new { }), HttpStatusCode.NotFound);
        await Expect(Mutate(isolated, companyPath + "/documents/SalesInvoice/" + Guid.NewGuid() + "/resend", new { }), HttpStatusCode.NotFound);
        Assert.Null(typeof(Program).Assembly.GetType("Embm.EFiscal.Api.Infrastructure.PreviewAuthenticationHandler"));
    }

    [PostgresFact]
    public async Task ProductionVendorRequiresPasswordAndFreshAuthenticatorCode()
    {
        using var production = Host("Production").WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Identity:EnableProductionVendorMfa"] = "true" })));
        using var browser = production.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(20);
        var email = Email("production-vendor");
        var admin = NewIdentity(email);
        admin.Kind = IdentityKind.Vendor;
        admin.DevelopmentFixture = false;
        var protector = production.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("VendorMfa.v1", admin.Id.ToString("N"));
        admin.Identity.VendorMfaSecret = protector.Protect(Convert.ToBase64String(key));
        await Db(async db => { db.Users.Add(admin); await db.SaveChangesAsync(); });

        await Expect(Mutate(browser, "/api/auth/vendor/login", new { email, password = _password }), HttpStatusCode.Unauthorized);
        var code = VendorMfa.Code(key, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        await Expect(Mutate(browser, "/api/auth/vendor/login", new { email, password = "wrong-password", mfaCode = code }), HttpStatusCode.Unauthorized);
        await Expect(Mutate(browser, "/api/auth/vendor/login", new { email, password = _password, mfaCode = code }), HttpStatusCode.NoContent);
        Assert.Equal("Vendor", (await Json(browser, "/api/auth/me")).GetProperty("kind").GetString());
        using var replay = production.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        await Expect(Mutate(replay, "/api/auth/vendor/login", new { email, password = _password, mfaCode = code }), HttpStatusCode.Unauthorized);
        await Expect(replay.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);

        var resetStamp = Guid.NewGuid();
        await Db(db => db.UserIdentities.Where(x => x.UserId == admin.Id).ExecuteUpdateAsync(update => update
            .SetProperty(x => x.VendorMfaSecret, (string?)null)
            .SetProperty(x => x.VendorMfaLastStep, (long?)null)
            .SetProperty(x => x.SecurityStamp, resetStamp)));
        await Expect(browser.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);

        var replacement = System.Security.Cryptography.RandomNumberGenerator.GetBytes(20);
        var replacementStep = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        await Db(db => VendorMfa.ReenrollAsync(db, production.Services, admin.Id, resetStamp, replacement, replacementStep - 1));
        await Db(db => Assert.ThrowsAsync<InvalidOperationException>(() =>
            VendorMfa.ReenrollAsync(db, production.Services, admin.Id, resetStamp, key, replacementStep)));
        await Expect(Mutate(replay, "/api/auth/vendor/login", new {
            email, password = _password, mfaCode = VendorMfa.Code(replacement, replacementStep)
        }), HttpStatusCode.NoContent);
        Assert.Equal("Vendor", (await Json(replay, "/api/auth/me")).GetProperty("kind").GetString());
    }

    [PostgresFact]
    public async Task CompanySenderAndTemplatesAreScopedValidatedAndVersioned()
    {
        using var owner = Browser();
        using var delegateBrowser = Browser();
        var (tenant, _, email) = await SeedSubscriber();
        await Login(owner, email, _password);
        var first = await CreateCompany(owner, tenant, "MAIL");
        var second = await CreateCompany(owner, tenant, "LAYOUT");
        var (foreign, _, foreignEmail) = await SeedSubscriber();
        using var other = Browser();
        await Login(other, foreignEmail, _password);

        string PathFor(Guid company) => $"/api/workspace/{tenant}/companies/{company}/configuration";
        var a = PathFor(first);
        var b = PathFor(second);
        var delegatedEmail = Email("company-admin");
        await Db(async db =>
        {
            var delegated = NewIdentity(delegatedEmail);
            db.AddRange(delegated, new SubscriberMembership { SubscriberId = tenant, UserId = delegated.Id, RoleId = "company-admin", CreatedAt = DateTimeOffset.UtcNow },
                new CompanyMembership { SubscriberId = tenant, UserId = delegated.Id, CompanyId = first });
            await db.SaveChangesAsync();
        });
        await Login(delegateBrowser, delegatedEmail, _password);
        await Expect(delegateBrowser.GetAsync(a + "/sender"), HttpStatusCode.OK);
        await Expect(delegateBrowser.GetAsync(b + "/sender"), HttpStatusCode.NotFound);
        await Expect(other.GetAsync(a + "/sender"), HttpStatusCode.NotFound);

        var profile = new SenderProfile("Sample sender", "sender@example.test", "reply@example.test", "platform", null, null, null, null,
            ["copy@example.test"], []);
        await Expect(Mutate(owner, a + "/sender/validate", profile with
        {
            Provider = "custom-smtp", SmtpHost = "127.0.0.1", SmtpPort = 587, TlsMode = "starttls", Authentication = "password"
        }), HttpStatusCode.BadRequest);
        await Expect(Mutate(owner, a + "/sender/validate", profile with
        {
            Provider = "custom-smtp", SmtpHost = "smtp.example.test", SmtpPort = 587, TlsMode = "implicit-tls", Authentication = "oauth2"
        }), HttpStatusCode.BadRequest);
        using var validation = await Mutate(owner, a + "/sender/validate", profile with
        {
            Provider = "custom-smtp", SmtpHost = "smtp.example.test", SmtpPort = 587, TlsMode = "starttls", Authentication = "oauth2"
        });
        Assert.Equal(HttpStatusCode.OK, validation.StatusCode);
        Assert.False((await validation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("connectivityChecked").GetBoolean());

        await Expect(Mutate(owner, a + "/sender", new SenderUpdate(0, profile), HttpMethod.Put), HttpStatusCode.OK);
        await Expect(Mutate(owner, a + "/sender", new SenderUpdate(0, profile), HttpMethod.Put), HttpStatusCode.Conflict);
        await Expect(Mutate(delegateBrowser, b + "/sender", new SenderUpdate(0, profile), HttpMethod.Put), HttpStatusCode.NotFound);
        Assert.Equal(JsonValueKind.Null, (await Json(owner, b + "/sender")).GetProperty("profile").ValueKind);
        var sender = await Json(owner, a + "/sender");
        Assert.False(sender.GetProperty("senderVerified").GetBoolean());
        Assert.False(sender.TryGetProperty("smtpPassword", out _));
        Assert.False(sender.GetProperty("smtpPasswordConfigured").GetBoolean());
        var unapproved = profile with { Provider = "custom-smtp", SmtpHost = "smtp.example.test", SmtpPort = 587,
            TlsMode = "starttls", Authentication = "password" };
        var secret = Guid.NewGuid().ToString("N");
        using var rejected = await Mutate(owner, a + "/sender", new SenderUpdate(1, unapproved, "sender@example.test", secret), HttpMethod.Put);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.DoesNotContain(secret, await rejected.Content.ReadAsStringAsync());

        var emailTemplate = new EmailTemplate("Invoice {{DocumentNumber}}", "Hello {{CustomerName}}", "{{CompanyName}}", null, null, true);
        var emails = a + "/templates/email/invoice";
        await Expect(Mutate(owner, emails, new TemplateInput("Unsafe markup", emailTemplate with { Body = "<script>alert(1)</script>" }, null)), HttpStatusCode.BadRequest);
        await Expect(Mutate(owner, emails, new TemplateInput("Unknown", emailTemplate with { Subject = "{{Secret}}" }, null)), HttpStatusCode.BadRequest);

        using var created = await Mutate(owner, emails, new TemplateInput("Invoice email", emailTemplate, null));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var item = a + "/templates/" + id;
        await Expect(owner.GetAsync(b + "/templates/" + id), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, b + "/templates/email/invoice/default", new SelectTemplateDefault(id), HttpMethod.Put), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, emails + "/default", new SelectTemplateDefault(id), HttpMethod.Put), HttpStatusCode.NoContent);
        await Expect(Mutate(owner, item, new TemplateInput("Updated email", emailTemplate with { Body = "Second version" }, null, 1), HttpMethod.Put), HttpStatusCode.OK);
        await Expect(Mutate(owner, item, new TemplateInput("Stale edit", emailTemplate, null, 1), HttpMethod.Put), HttpStatusCode.Conflict);
        await Expect(Mutate(owner, item + "/restore", new ChangeVersion(1, 2)), HttpStatusCode.OK);
        var detail = await Json(owner, item);
        Assert.Equal("Hello {{CustomerName}}", detail.GetProperty("content").GetProperty("body").GetString());
        Assert.Equal(3, detail.GetProperty("history").GetArrayLength());
        Assert.True(detail.GetProperty("template").GetProperty("isDefault").GetBoolean());

        using var preview = await Mutate(owner, a + "/email-preview/invoice", new PreviewInput(emailTemplate));
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal("Hello Sample Customer", (await preview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("body").GetString());
        await Expect(Mutate(owner, a + "/email-preview/invoice/test", new PreviewInput(emailTemplate)), HttpStatusCode.OK);
        var mailPath = Path.Combine(_mail, "company-previews");
        var sample = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Assert.Single(Directory.GetFiles(mailPath, "*.json"))));
        Assert.Equal("customer@example.test", sample.GetProperty("recipient").GetString());
        Assert.Equal("preview@example.test", sample.GetProperty("sender").GetString());
        Assert.Equal(1, (await Json(owner, a + "/sender")).GetProperty("sampleHistory").GetArrayLength());

        var layouts = a + "/templates/pdf/credit-memo";
        var layout = (await Json(owner, layouts)).GetProperty("defaultContent").Deserialize<PdfLayout>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.True(layout.StandardFiscalLayout);
        await Expect(Mutate(owner, layouts, new TemplateInput("Company PDF", null, layout)), HttpStatusCode.Forbidden);
        await Expect(Mutate(owner, layouts + "/default", new SelectTemplateDefault(Guid.NewGuid()), HttpMethod.Put), HttpStatusCode.Forbidden);
        Assert.Empty((await Json(owner, layouts)).GetProperty("templates").EnumerateArray());
        Assert.Empty((await Json(owner, a + "/templates/pdf/invoice")).GetProperty("templates").EnumerateArray());
        Assert.Empty((await Json(owner, b + "/templates/pdf/credit-memo")).GetProperty("templates").EnumerateArray());

        var configuration = _app.Services.GetRequiredService<IConfiguration>();
        const string relay = "CompanySmtp:ApprovedRelays:0:";
        configuration[relay + "Company"] = first.ToString();
        configuration[relay + "Host"] = unapproved.SmtpHost;
        configuration[relay + "Port"] = "587";
        configuration[relay + "Sender"] = unapproved.SenderEmail;
        var approved = new SenderUpdate(1, unapproved with { SenderName = "Updated sender" }, "smtp-login@example.test", secret);
        await Expect(Mutate(owner, b + "/sender", approved with { ExpectedRevision = 0 }, HttpMethod.Put), HttpStatusCode.BadRequest);
        await Expect(Mutate(owner, a + "/sender", approved, HttpMethod.Put), HttpStatusCode.OK);
        var configured = await Json(owner, a + "/sender");
        Assert.True(configured.GetProperty("smtpPasswordConfigured").GetBoolean());
        Assert.False(configured.GetProperty("senderVerified").GetBoolean());
        Assert.DoesNotContain(secret, configured.GetRawText());
        await Db(async db =>
        {
            var protectedCredentials = await db.Set<CompanySmtpCredential>().SingleAsync(x => x.SubscriberId == tenant && x.CompanyId == first);
            Assert.Equal(2, protectedCredentials.SenderRevision);
            Assert.DoesNotContain(secret, protectedCredentials.ProtectedCredentials);
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => CompanySmtp.OpenRelaySocket("127.0.0.1", 587, CancellationToken.None));

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
        string Audit(Guid company) =>
            $"/api/workspace/{tenant}/companies/{company}/reports/audit?from={today:yyyy-MM-dd}&through={today:yyyy-MM-dd}&activity=action";
        var senderAudit = await Json(owner, Audit(first) + "&q=CompanyEmailSettingsSaved");
        Assert.DoesNotContain(secret, senderAudit.GetRawText());
        Assert.DoesNotContain("smtp-login@example.test", senderAudit.GetRawText());
        var changedSender = senderAudit.GetProperty("items")[0];
        Assert.Equal("Saved company email settings", changedSender.GetProperty("description").GetString());
        var nameChange = Assert.Single(changedSender.GetProperty("changes").EnumerateArray(),
            change => change.GetProperty("field").GetString() == "Sender name");
        Assert.Equal("Sample sender", nameChange.GetProperty("previous").GetString());
        Assert.Equal("Updated sender", nameChange.GetProperty("current").GetString());
        Assert.DoesNotContain("Updated sender", (await Json(owner, Audit(second))).GetRawText());
        await Expect(other.GetAsync(Audit(first)), HttpStatusCode.NotFound);

        using var auditor = Browser();
        var auditorEmail = Email("settings-auditor");
        await Db(async db =>
        {
            var reader = NewIdentity(auditorEmail);
            db.AddRange(reader, new SubscriberMembership { SubscriberId = tenant, UserId = reader.Id, RoleId = Permissions.Auditor, CreatedAt = DateTimeOffset.UtcNow },
                new CompanyMembership { SubscriberId = tenant, UserId = reader.Id, CompanyId = first });
            await db.SaveChangesAsync();
        });
        await Login(auditor, auditorEmail, _password);
        var restricted = await Json(auditor, Audit(first) + "&q=CompanyEmailSettingsSaved");
        Assert.NotEmpty(restricted.GetProperty("items").EnumerateArray());
        Assert.All(restricted.GetProperty("items").EnumerateArray(), row => Assert.Empty(row.GetProperty("changes").EnumerateArray()));

        var newPassword = Guid.NewGuid().ToString("N");
        await Expect(Mutate(delegateBrowser, "/api/auth/password", new PasswordRequest(_password, newPassword, newPassword), HttpMethod.Put),
            HttpStatusCode.NoContent);
        var securityAudit = await Json(owner, Audit(first) + "&q=PasswordChanged");
        var changedPassword = Assert.Single(securityAudit.GetProperty("items").EnumerateArray());
        Assert.Equal("Changed account password", changedPassword.GetProperty("description").GetString());
        Assert.Equal("Account security", changedPassword.GetProperty("module").GetString());
        Assert.Empty(changedPassword.GetProperty("changes").EnumerateArray());
        Assert.DoesNotContain(newPassword, securityAudit.GetRawText());
        Assert.Empty((await Json(owner, Audit(second) + "&q=PasswordChanged")).GetProperty("items").EnumerateArray());
    }

    private WebApplicationFactory<Program> Host(string environment) => _host.WithWebHostBuilder(builder => builder.UseEnvironment(environment)
        .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> {
            ["ConnectionStrings:Efiscal"] = _database, ["Identity:DevelopmentMailbox"] = _mail,
            ["CompanyStorage:Required"] = "false",
            ["Identity:EnableLocalVendorLogin"] = "true", ["Identity:EnableLocalRegulatorLogin"] = "true",
            ["Billing:EnableSelfServiceCheckout"] = "true"
        })).ConfigureServices(services =>
        {
            services.AddSingleton<CompanySmtpSubmission>((profile, credentials, message, ct) =>
                (_smtpSubmission ?? CompanySmtp.SubmitToRelay)(profile, credentials, message, ct));
            services.AddSingleton<IDocumentDeliveryAdapter>(provider => new FaultInjectingDelivery(
                provider.GetRequiredService<DevelopmentMailPolicy>(), provider.GetRequiredService<IConfiguration>(), this));
            services.AddSingleton<IDocumentPdfRenderer>(provider => new FaultInjectingRenderer(
                provider.GetRequiredService<DocumentPdf>(), this));
        }));

    private HttpClient Browser() => _app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    private async Task Db(Func<EfiscalDbContext, Task> action)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<EfiscalDbContext>());
    }

    private string RecoveryCode(string email) =>
        System.Text.RegularExpressions.Regex.Match(Message(email, "Reset your password").GetProperty("body").GetString()!, @"[0-9]{8}").Value;

    private async Task<string> VerifyRecovery(HttpClient client, string email)
    {
        var code = RecoveryCode(email);
        Assert.Equal(8, code.Length);
        const string endpoint = "/api/auth/verify-reset-code";
        await Expect(Mutate(client, endpoint, new { email, code = code == "00000000" ? "00000001" : "00000000" }), HttpStatusCode.BadRequest);
        using var result = await Mutate(client, endpoint, new { email, code });
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        await Expect(Mutate(client, endpoint, new { email, code }), HttpStatusCode.BadRequest);
        return (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    private string Mail(string email, string subject) => new Uri(Message(email, subject).GetProperty("url").GetString()!).Fragment.Split('=')[1];

    private JsonElement Message(string email, string subject) => Directory.GetFiles(_mail, "*.json").OrderDescending().Select(File.ReadAllText)
        .Select(value => JsonSerializer.Deserialize<JsonElement>(value)).Where(item => item.GetProperty("recipient").GetString() == email &&
            item.GetProperty("subject").GetString() == subject)
        .First();

    private static async Task<HttpResponseMessage> Mutate(HttpClient client, string path, object? body = null, HttpMethod? method = null)
    {
        var csrf = (await Json(client, "/api/auth/csrf")).GetProperty("token").GetString()!;
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, path);
        request.Headers.Add("X-EFiscal-CSRF", csrf);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }
    private static async Task<JsonElement> Json(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    private static async Task Expect(Task<HttpResponseMessage> call, HttpStatusCode code)
    {
        using var response = await call;
        Assert.Equal(code, response.StatusCode);
    }
    private static Task Login(HttpClient client, string email, string password) =>
        Expect(Mutate(client, "/api/auth/login", new { email, password }), HttpStatusCode.NoContent);

    private RegisterRequest Registration(string email) =>
        new(email, "Synthetic Owner", "09000000000", "b2b", "Synthetic Company", _password, _password, true, true, "business", "annual");
    private static string Email(string prefix) => $"{prefix}-{Guid.NewGuid():N}@example.test";
    private User NewIdentity(string email)
    {
        var now = DateTimeOffset.UtcNow;
        var user = new User { FullName = "Synthetic Owner", Mobile = "09000000000", Status = IdentityStatus.Verified, VerifiedAt = now,
            CreatedAt = now, DevelopmentFixture = true };
        user.Identity = new UserIdentity { UserId = user.Id, Email = email, NormalizedEmail = email.ToUpperInvariant(),
            PasswordHash = new PasswordHasher<User>().HashPassword(user, _password) };
        return user;
    }
    private async Task<(Guid Tenant, Guid Owner, string Email)> SeedSubscriber()
    {
        var email = Email("owner");
        var user = NewIdentity(email);
        var subscriber = new Subscriber { Name = "Synthetic Subscriber", Status = CommercialStatus.Active, PlanId = "business", Billing = "annual",
            CompanyLimit = 3, UserLimit = 10, DevelopmentFixture = true, CreatedAt = DateTimeOffset.UtcNow };
        await Db(async db =>
        {
            db.AddRange(user, subscriber, new SubscriberMembership { SubscriberId = subscriber.Id, UserId = user.Id, RoleId = Permissions.Owner, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        return (subscriber.Id, user.Id, email);
    }
    private static DateOnly ManilaToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime);
    private static CreateCompanyRequest Form(string code) => new(
        new CompanyInput(code, code + " Synthetic Company", null, "Corporation", "Test location", "company@example.test", "09000000000"),
        new TaxpayerInput("000000000", "VAT", "001", ManilaToday().AddDays(-1), null, null),
        new BranchInput("HeadOffice", "HQ", "Test Head Office", "Test location", null, null, null));
    private static BranchInput Branch(string code) => new("Branch", code, "Synthetic branch", "Test location", null, null, null);
    private async Task<Guid> CreateCompany(HttpClient client, Guid subscriber, string code, bool? hasBranches = null)
    {
        using var vendor = await ConnectorVendor(TenantEndpoints.OnboardClients);
        using var response = await Mutate(vendor, $"/api/vendor/onboarding/{subscriber}/companies", Form(code) with { HasBranches = hasBranches });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetGuid();
        await Expect(Mutate(client, $"/api/workspace/{subscriber}/context", new { companyId = id, branchId = created.GetProperty("branchId").GetGuid() }),
            HttpStatusCode.NoContent);
        return id;
    }
}
