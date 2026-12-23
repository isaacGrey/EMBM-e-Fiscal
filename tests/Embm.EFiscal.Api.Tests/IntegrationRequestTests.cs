using System.Net;
using System.Text.Json;
using Embm.EFiscal.Api.Modules.Connect;
using Embm.EFiscal.Api.Modules.Tenants;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed partial class IdentityTenantTests
{
    private const string IntegrationQueue = "/api/vendor/onboarding/integration-requests";

    [PostgresFact]
    public async Task MarketplaceRequestsRequireVendorApprovalForEachCompanyAndConnector()
    {
        using var owner = await BillingBuyer();
        using var vendor = await ConnectorVendor(TenantEndpoints.OnboardClients);
        using var limitedVendor = await ConnectorVendor(ConnectorRules.View);
        var company = await PaidCompany(owner, "APPROVAL");
        var sibling = await CreateCompany(owner, company.Subscriber, "APPROVAL-SIBLING");
        var path = ConnectPath(company);
        var siblingPath = $"/api/workspace/{company.Subscriber}/companies/{sibling}/connect";
        const string accounting = "/catalog/development-accounting";
        await Expect(Mutate(owner, path + accounting + "/authorize", new { }), HttpStatusCode.NotFound);
        var request = await RequestJson(owner, path + accounting + "/request", new { });
        var id = request.GetProperty("id").GetGuid();
        Assert.Equal(id, (await RequestJson(owner, path + accounting + "/request", new { })).GetProperty("id").GetGuid());
        Assert.Equal("Pending", (await Json(owner, path + accounting)).GetProperty("requestStatus").GetString());
        await Expect(Mutate(owner, path + accounting + "/authorize", new { }), HttpStatusCode.NotFound);
        var pending = await PendingIntegration(vendor, id);
        await Expect(Mutate(limitedVendor, IntegrationQueue + $"/{id}/decision", new { status = "Approved", requestedAt = pending }), HttpStatusCode.Forbidden);
        await Expect(Mutate(vendor, IntegrationQueue + $"/{id}/decision", new { status = "Declined", requestedAt = pending }), HttpStatusCode.NoContent);
        Assert.True((await Json(owner, path + accounting)).GetProperty("canRequest").GetBoolean());
        await RequestJson(owner, path + accounting + "/request", new { });
        await Expect(Mutate(vendor, IntegrationQueue + $"/{id}/decision", new { status = "Approved", requestedAt = pending }), HttpStatusCode.Conflict);
        await ApproveIntegration(owner, path, "development-accounting", vendor);
        Assert.True((await Json(owner, path + accounting)).GetProperty("canConnect").GetBoolean());
        await Expect(Mutate(owner, path + accounting + "/authorize", new { }), HttpStatusCode.OK);
        await Expect(Mutate(owner, siblingPath + accounting + "/authorize", new { }), HttpStatusCode.NotFound);
        await Expect(Mutate(owner, path + "/catalog/development-commerce/authorize", new { }), HttpStatusCode.NotFound);
    }

    private async Task ApproveIntegration(HttpClient owner, string path, string code, HttpClient? reviewer = null)
    {
        var request = await RequestJson(owner, path + "/catalog/" + code + "/request", new { });
        if (request.GetProperty("status").GetString() == "Approved") return;
        using var suppliedReviewer = reviewer is null ? await ConnectorVendor(TenantEndpoints.OnboardClients) : null;
        var vendor = reviewer ?? suppliedReviewer!;
        var id = request.GetProperty("id").GetGuid();
        await Expect(Mutate(vendor, IntegrationQueue + $"/{id}/decision", new { status = "Approved",
            requestedAt = await PendingIntegration(vendor, id) }), HttpStatusCode.NoContent);
    }

    private static async Task<DateTimeOffset> PendingIntegration(HttpClient vendor, Guid id) =>
        (await Json(vendor, IntegrationQueue)).GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == id)
            .GetProperty("requestedAt").GetDateTimeOffset();
}
