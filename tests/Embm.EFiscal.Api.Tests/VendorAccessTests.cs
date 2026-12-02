using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Embm.EFiscal.Api.Modules.Connect;
using Embm.EFiscal.Api.Modules.Identity;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed partial class IdentityTenantTests
{
    [PostgresFact]
    public async Task ScopedVendorAccessAdministrationRevokesSessionsAndAuditsSuspension()
    {
        const string path = "/api/vendor/access/users";
        var email = Email("access-fixture");
        var ordinaryEmail = Email("access-ordinary");
        var user = NewIdentity(email);
        user.DevelopmentFixture = true;
        var ordinary = NewIdentity(ordinaryEmail);
        ordinary.DevelopmentFixture = false;
        await Db(async db =>
        {
            db.Users.AddRange(user, ordinary);
            await db.SaveChangesAsync();
        });

        using var admin = await ConnectorVendor(VendorAccessEndpoints.Manage);
        using var vendor = await ConnectorVendor(ConnectorRules.View);
        using var customer = Browser();
        await Login(customer, email, _password);
        await Expect(vendor.GetAsync(path), HttpStatusCode.Forbidden);
        await Expect(vendor.GetAsync("/api/vendor/access/financial-rules"), HttpStatusCode.Forbidden);
        var rules = await admin.GetFromJsonAsync<JsonElement>("/api/vendor/access/financial-rules");
        var withholding = Assert.Single(rules.EnumerateArray(), x => x.GetProperty("id").GetString() == "PH-WITHHOLDING");
        Assert.Equal("ReferenceOnly", withholding.GetProperty("verificationStatus").GetString());
        await Expect(customer.GetAsync(path), HttpStatusCode.Forbidden);
        await Expect(admin.GetAsync(path + "/" + ordinary.Id), HttpStatusCode.NotFound);
        var matches = await admin.GetFromJsonAsync<JsonElement>(path + "?q=" + Uri.EscapeDataString(email));
        Assert.Equal(user.Id, Assert.Single(matches.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var detail = path + "/" + user.Id;
        var before = await admin.GetFromJsonAsync<JsonElement>(detail);
        var session = Assert.Single(before.GetProperty("sessions").EnumerateArray()).GetProperty("id").GetGuid();

        using var unprotected = await admin.PostAsJsonAsync(detail + "/status", new { status = "Suspended" });
        Assert.Equal(HttpStatusCode.BadRequest, unprotected.StatusCode);
        await Expect(Mutate(admin, detail + "/sessions/" + session + "/revoke", new { }), HttpStatusCode.NoContent);
        await Expect(Mutate(admin, detail + "/sessions/" + session + "/revoke", new { }), HttpStatusCode.NoContent);
        await Expect(customer.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);

        await Login(customer, email, _password);
        await Expect(Mutate(admin, detail + "/status", new { status = "Suspended" }), HttpStatusCode.NoContent);
        await Expect(customer.GetAsync("/api/auth/me"), HttpStatusCode.Unauthorized);
        await Expect(Mutate(customer, "/api/auth/login", new { email, password = _password }), HttpStatusCode.Unauthorized);
        await Expect(Mutate(admin, detail + "/status", new { status = "Verified" }), HttpStatusCode.NoContent);
        await Login(customer, email, _password);

        var after = await admin.GetFromJsonAsync<JsonElement>(detail);
        Assert.Equal("Verified", after.GetProperty("user").GetProperty("status").GetString());
        Assert.Single(after.GetProperty("sessions").EnumerateArray());
        Assert.Equal(new[] { "AccessAdministration.Verified", "AccessAdministration.Suspended", "AccessAdministration.SessionRevoked" },
            after.GetProperty("audit").EnumerateArray().Select(x => x.GetProperty("action").GetString()));
    }
    [PostgresFact]
    public async Task VendorAssignmentsReuseClientRoleAndCompanyBoundaries()
    {
        var (tenant, ownerId, ownerEmail) = await SeedSubscriber();
        var (otherTenant, _, otherEmail) = await SeedSubscriber();
        using var owner = Browser();
        using var other = Browser();
        await Login(owner, ownerEmail, _password);
        await Login(other, otherEmail, _password);
        var company = await CreateCompany(owner, tenant, "ACCESS");
        var outsideCompany = await CreateCompany(other, otherTenant, "OUTSIDE");
        var member = NewIdentity(Email("access-member"));
        await Db(async db =>
        {
            db.Users.Add(member);
            db.SubscriberMemberships.Add(new SubscriberMembership
            {
                SubscriberId = tenant, UserId = member.Id, RoleId = "readonly", CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        });
        using var admin = await ConnectorVendor(VendorAccessEndpoints.Manage);
        var workspace = "/api/vendor/access/users/";
        var path = workspace + member.Id + "/memberships/" + tenant;
        var valid = new RoleRequest("accountant", [company]);
        await Expect(Mutate(admin, path, new RoleRequest(Permissions.Owner, [company]), HttpMethod.Put), HttpStatusCode.Forbidden);
        await Expect(Mutate(admin, path, new RoleRequest("accountant", [outsideCompany]), HttpMethod.Put), HttpStatusCode.NotFound);
        await Expect(Mutate(admin, workspace + ownerId + "/memberships/" + tenant, valid, HttpMethod.Put), HttpStatusCode.Conflict);
        await Expect(Mutate(admin, path, valid, HttpMethod.Put), HttpStatusCode.NoContent);
        await Db(async db =>
        {
            var membership = await db.SubscriberMemberships.SingleAsync(x => x.UserId == member.Id && x.SubscriberId == tenant);
            Assert.Equal("accountant", membership.RoleId);
            Assert.Equal(company, await db.CompanyMemberships.Where(x => x.UserId == member.Id).Select(x => x.CompanyId).SingleAsync());
            Assert.True(await db.SecurityAudits.AnyAsync(x => x.TargetId == member.Id && x.Action == "AccessAdministration.MembershipAssigned"));
        });
    }

}
