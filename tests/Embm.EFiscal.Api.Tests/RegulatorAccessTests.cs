using System.Net;
using System.Net.Http.Json;
using System.IO.Compression;
using System.Xml.Linq;
using Embm.EFiscal.Api.Modules.Connect;
using Embm.EFiscal.Api.Modules.Reporting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed partial class IdentityTenantTests
{
    [PostgresFact]
    public async Task VendorAssignsExplicitCompanyGrantAndReaderLosesAccessOnRevocation()
    {
        using var owner = await BillingBuyer();
        var first = await PaidCompany(owner, "BIRFIRST");
        var second = await CreateCompany(owner, first.Subscriber, "BIRSECOND");
        var otherBranch = (await Json(owner, $"/api/workspace/{first.Subscriber}/companies/{second}/branches"))
            .EnumerateArray().First().GetProperty("id").GetGuid();
        using var provisioningVendor = await ConnectorVendor(Modules.Tenants.TenantEndpoints.OnboardClients);
        using var siblingResponse = await Mutate(provisioningVendor, $"/api/vendor/onboarding/{first.Subscriber}/companies/{first.Company}/branches",
            Branch("DISTRICT") with { RdoCode = "009" });
        Assert.Equal(HttpStatusCode.Created, siblingResponse.StatusCode);
        var siblingBranch = (await siblingResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetGuid();
        var invoice = Input(first, "SalesInvoice") with { Date = ManilaToday() };
        var document = await CommitDocument(owner, first, "SalesInvoice", invoice, await DocPreview(owner, first, "SalesInvoice", invoice));
        var siblingInvoice = invoice with { BranchId = siblingBranch };
        await CommitDocument(owner, first, "SalesInvoice", siblingInvoice, await DocPreview(owner, first, "SalesInvoice", siblingInvoice));
        var order = Input(first, "SalesOrder") with { Date = invoice.Date };
        var committedOrder = await CommitDocument(owner, first, "SalesOrder", order, await DocPreview(owner, first, "SalesOrder", order));
        var ownerEmail = (await Json(owner, "/api/auth/me")).GetProperty("email").GetString()!;
        await Expect(Mutate(owner, "/api/auth/logout"), HttpStatusCode.NoContent);
        await Login(owner, ownerEmail, _password);
        await Expect(Mutate(owner, $"/api/workspace/{first.Subscriber}/context",
            new { companyId = first.Company, branchId = siblingBranch }), HttpStatusCode.NoContent);
        await Expect(Mutate(owner, $"/api/workspace/{first.Subscriber}/context",
            new { companyId = first.Company }), HttpStatusCode.NoContent);
        await Json(owner, $"/api/workspace/{first.Subscriber}/companies/{first.Company}");

        using var admin = await ConnectorVendor(VendorRegulatorAccess.Manage);
        using var monitor = await ConnectorVendor(ConnectorRules.View);
        var root = $"/api/vendor/companies/{first.Subscriber}";
        var access = $"{root}/{first.Company}/bir-access";
        var email = Email("bir-synthetic");
        var profile = new { email, fullName = "Fictional regulator", password = _password };
        await Expect(Mutate(monitor, access + "/identities", profile), HttpStatusCode.Forbidden);
        await Expect(Mutate(owner, access + "/identities", profile), HttpStatusCode.Forbidden);
        var user = (await RequestJson(admin, access + "/identities", profile)).GetProperty("userId").GetGuid();

        object Grant(Guid? branch, string? rdoCode = null) => new { userId = user, branchId = branch, rdoCode,
            categories = new[] { "company", "documents", "tax-summary", "structured", "audit", "sales-orders", "master-data", "users", "connections",
                "templates", "delivery", "numbering", "authorizations" },
            canExport = true, reference = "Fictional authorization", startsAt = DateTimeOffset.UtcNow.AddMinutes(-2),
            expiresAt = DateTimeOffset.UtcNow.AddDays(1) };
        await Expect(Mutate(admin, access + "/grants", Grant(otherBranch)), HttpStatusCode.BadRequest);
        await Expect(Mutate(admin, access + "/grants", Grant(first.Branch)), HttpStatusCode.BadRequest);
        await Expect(Mutate(admin, access + "/grants", Grant(null, "009")), HttpStatusCode.BadRequest);
        await Expect(Mutate(admin, access + "/grants", Grant(siblingBranch, "001")), HttpStatusCode.BadRequest);
        await Expect(Mutate(admin, $"{root}/{second}/bir-access/grants", Grant(null)), HttpStatusCode.BadRequest);
        var reusable = new { email = Email("bir-reusable"), profile.fullName, profile.password, useCompanyGrants = true };
        var reusableUser = (await RequestJson(admin, access + "/identities", reusable)).GetProperty("userId").GetGuid();
        var reusableGrant = new { userId = reusableUser, branchId = (Guid?)null, categories = new[] { "audit" },
            canExport = false, reference = "Fictional selected company assignment", startsAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            expiresAt = DateTimeOffset.UtcNow.AddDays(1) };
        await Expect(Mutate(admin, $"{root}/{second}/bir-access/grants", reusableGrant), HttpStatusCode.OK);
        using var reusableReader = Browser();
        await Expect(Mutate(reusableReader, "/api/auth/bir/login", reusable), HttpStatusCode.NoContent);
        Assert.Equal(second, Assert.Single((await Json(reusableReader, "/api/bir/grants")).GetProperty("items").EnumerateArray())
            .GetProperty("companyId").GetGuid());
        var districtProfile = new { email = Email("bir-district"), fullName = "Fictional RDO reviewer", password = _password, rdoCode = "001" };
        var districtUser = (await RequestJson(admin, access + "/identities", districtProfile)).GetProperty("userId").GetGuid();
        object DistrictGrant(Guid? branch) => new { userId = districtUser, branchId = branch, categories = new[] { "audit" },
            canExport = false, reference = "Fictional district assignment", startsAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            expiresAt = DateTimeOffset.UtcNow.AddDays(1) };
        await Expect(Mutate(admin, access + "/grants", DistrictGrant(siblingBranch)), HttpStatusCode.BadRequest);
        await Expect(Mutate(admin, $"{root}/{second}/bir-access/grants", DistrictGrant(null)), HttpStatusCode.OK);
        using var districtReader = Browser();
        await Expect(Mutate(districtReader, "/api/auth/bir/login", districtProfile), HttpStatusCode.NoContent);
        Assert.Empty((await Json(districtReader, "/api/bir/grants?rdo=009")).GetProperty("items").EnumerateArray());
        Assert.Equal(second, Assert.Single((await Json(districtReader, "/api/bir/grants?rdo=001")).GetProperty("items").EnumerateArray())
            .GetProperty("companyId").GetGuid());
        var syntheticPdf = "%PDF-1.4\n% Fictional assignment evidence\n%%EOF"u8.ToArray();
        async Task<HttpResponseMessage> UploadGrant(byte[] evidence)
        {
            var csrf = (await Json(admin, "/api/auth/csrf")).GetProperty("token").GetString()!;
            using var request = new HttpRequestMessage(HttpMethod.Post, access + "/grants");
            request.Headers.Add("X-EFiscal-CSRF", csrf);
            using var multipart = new MultipartFormDataContent();
            multipart.Add(JsonContent.Create(Grant(null)), "metadata");
            multipart.Add(new ByteArrayContent(evidence), "evidence", "fictional-authorization.pdf");
            request.Content = multipart;
            return await admin.SendAsync(request);
        }
        await Expect(UploadGrant("Invalid PDF"u8.ToArray()), HttpStatusCode.BadRequest);
        using var granted = await UploadGrant(syntheticPdf);
        Assert.Equal(HttpStatusCode.OK, granted.StatusCode);
        var grant = (await granted.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetGuid();
        var evidencePath = $"{access}/grants/{grant}/evidence";
        await Expect(admin.GetAsync($"{root}/{second}/bir-access/grants/{grant}/evidence"), HttpStatusCode.NotFound);
        await Expect(monitor.GetAsync(evidencePath), HttpStatusCode.Forbidden);
        using var evidenceDownload = await admin.GetAsync(evidencePath);
        Assert.Equal(HttpStatusCode.OK, evidenceDownload.StatusCode);
        Assert.Equal("attachment", evidenceDownload.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(syntheticPdf, await evidenceDownload.Content.ReadAsByteArrayAsync());
        var listItem = Assert.Single((await Json(admin, access)).GetProperty("items").EnumerateArray());
        Assert.Equal("fictional-authorization.pdf", listItem.GetProperty("evidence").GetProperty("filename").GetString());
        Assert.Equal("001", listItem.GetProperty("rdoCode").GetString());

        using var reader = Browser();
        await Expect(Mutate(reader, "/api/auth/login", profile), HttpStatusCode.Unauthorized);
        await Expect(Mutate(reader, "/api/auth/bir/login", profile), HttpStatusCode.NoContent);
        var activeGrant = Assert.Single((await Json(reader, "/api/bir/grants")).GetProperty("items").EnumerateArray());
        Assert.Equal("001", activeGrant.GetProperty("rdoCode").GetString());
        await Expect(reader.GetAsync("/api/vendor/monitoring/overview"), HttpStatusCode.Forbidden);
        await Expect(reader.GetAsync(evidencePath), HttpStatusCode.Forbidden);
        await Expect(Mutate(reader, $"/api/workspace/{first.Subscriber}/companies/{first.Company}/reporting/settings", new { }, HttpMethod.Put),
            HttpStatusCode.Forbidden);

        string Path(Guid company, Guid? branch = null) => "/api/bir/records/documents?grantId=" + grant +
            $"&subscriberId={first.Subscriber}&companyId={company}&from={invoice.Date:yyyy-MM-dd}&through={invoice.Date:yyyy-MM-dd}" +
            (branch is null ? "" : "&branchId=" + branch);
        var result = Assert.Single((await Json(reader, Path(first.Company))).GetProperty("items").EnumerateArray());
        Assert.Equal(document.GetProperty("id").GetGuid(), result.GetProperty("id").GetGuid());
        var revenuePath = $"/api/bir/reports/revenue?from={invoice.Date:yyyy-MM-dd}&through={invoice.Date:yyyy-MM-dd}&rdo=";
        var revenue = await Json(reader, revenuePath + "001");
        var companyRevenue = Assert.Single(revenue.GetProperty("companies").EnumerateArray());
        Assert.Equal(first.Company, companyRevenue.GetProperty("companyId").GetGuid());
        Assert.Equal(1, companyRevenue.GetProperty("invoices").GetInt32());
        Assert.Equal(result.GetProperty("total").GetDecimal() - result.GetProperty("vat").GetDecimal(),
            companyRevenue.GetProperty("netSales").GetDecimal());
        Assert.Equal(companyRevenue.GetProperty("netSales").GetDecimal(),
            Assert.Single(revenue.GetProperty("monthly").EnumerateArray()).GetProperty("netSales").GetDecimal());
        using var revenueExport = await reader.GetAsync(revenuePath + "001&export=true");
        Assert.Equal(HttpStatusCode.OK, revenueExport.StatusCode);
        Assert.Equal(Modules.MasterData.MasterSpreadsheet.ExcelMediaType, revenueExport.Content.Headers.ContentType?.MediaType);
        using (var archive = new ZipArchive(await revenueExport.Content.ReadAsStreamAsync()))
        using (var sheet = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open())
        {
            XNamespace xml = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var net = Assert.Single(XDocument.Load(sheet).Descendants(xml + "c"), cell => (string?)cell.Attribute("r") == "J2");
            Assert.Equal(companyRevenue.GetProperty("netSales").GetDecimal(), (decimal)net.Element(xml + "v")!);
        }
        await Expect(reader.GetAsync(revenuePath + "009"), HttpStatusCode.NotFound);
        await Expect(districtReader.GetAsync(revenuePath + "001"), HttpStatusCode.NotFound);
        var drillDown = Assert.Single((await Json(reader, Path(first.Company) + "&documentId=" + result.GetProperty("id").GetGuid()))
            .GetProperty("items").EnumerateArray());
        Assert.Equal(result.GetProperty("number").GetString(), drillDown.GetProperty("number").GetString());
        Assert.NotEmpty(drillDown.GetProperty("lines").EnumerateArray());
        using var workbook = await reader.GetAsync(Path(first.Company) + "&export=true&format=xlsx");
        Assert.Equal(HttpStatusCode.OK, workbook.StatusCode);
        Assert.Equal(Modules.MasterData.MasterSpreadsheet.ExcelMediaType, workbook.Content.Headers.ContentType?.MediaType);
        var companyRows = (await Json(reader, Path(first.Company).Replace("/records/documents", "/records/company"))).GetProperty("items");
        Assert.Equal("BIRFIRST Synthetic Company", Assert.Single(companyRows.EnumerateArray()).GetProperty("company").GetString());
        var structure = (await Json(reader, Path(first.Company).Replace("/records/documents", "/records/structured"))).GetProperty("items");
        Assert.Equal(document.GetProperty("id").GetGuid(), Assert.Single(structure.EnumerateArray()).GetProperty("documentId").GetGuid());
        string Module(string category) => Path(first.Company).Replace("/records/documents", "/records/" + category);
        var orderRow = Assert.Single((await Json(reader, Module("sales-orders"))).GetProperty("items").EnumerateArray());
        Assert.Equal(committedOrder.GetProperty("id").GetGuid(), orderRow.GetProperty("id").GetGuid());
        var masters = Assert.Single((await Json(reader, Module("master-data") + "&masterKind=items")).GetProperty("items").EnumerateArray());
        Assert.Equal("SERVICE", masters.GetProperty("code").GetString());
        Assert.False(masters.TryGetProperty("data", out _));
        var account = Assert.Single((await Json(reader, Module("users"))).GetProperty("items").EnumerateArray());
        Assert.Equal("owner", account.GetProperty("role").GetString());
        Assert.False(account.TryGetProperty("email", out _));
        foreach (var category in new[] { "connections", "templates", "delivery", "numbering", "authorizations" })
            Assert.True((await Json(reader, Module(category))).TryGetProperty("items", out _));
        await Expect(reader.GetAsync(Module("master-data") + "&branchId=" + first.Branch), HttpStatusCode.NotFound);
        await Expect(districtReader.GetAsync(Module("users")), HttpStatusCode.NotFound);
        await Expect(reader.GetAsync(Path(second)), HttpStatusCode.NotFound);
        await Expect(reader.GetAsync(Path(first.Company, otherBranch)), HttpStatusCode.NotFound);
        Assert.Empty((await Json(reader, Path(first.Company, siblingBranch))).GetProperty("items").EnumerateArray());
        await Expect(reader.GetAsync(Path(first.Company) + "&rdo=009&export=true"), HttpStatusCode.NotFound);
        var exported = await Json(reader, Path(first.Company) + "&export=true");
        Assert.Equal(document.GetProperty("id").GetGuid(), Assert.Single(exported.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var auditPath = Path(first.Company).Replace("/records/documents", "/records/audit");
        var signIn = Assert.Single((await Json(reader, auditPath + "&activity=session&q=UserSignedIn&export=true"))
            .GetProperty("items").EnumerateArray());
        Assert.Equal("UserSignedIn", signIn.GetProperty("action").GetString());
        var audit = (await Json(reader, auditPath)).GetProperty("items").EnumerateArray().ToArray();
        Assert.Contains(audit, x => x.GetProperty("kind").GetString() == "access");
        Assert.Contains(audit, x => x.GetProperty("action").GetString() == "Documents.SalesInvoice.Committed");
        Assert.DoesNotContain(audit, x => x.GetProperty("branch").GetString() == "Synthetic branch");
        Assert.Empty((await Json(reader, auditPath + "&branchId=" + siblingBranch)).GetProperty("items").EnumerateArray());
        await Expect(Mutate(admin, $"{root}/{second}/bir-access/grants/{grant}/revoke"), HttpStatusCode.NotFound);
        await Expect(Mutate(admin, $"{access}/grants/{grant}/revoke"), HttpStatusCode.NoContent);
        await Expect(reader.GetAsync(Path(first.Company)), HttpStatusCode.NotFound);
        await Expect(reader.GetAsync(revenuePath + "001"), HttpStatusCode.NotFound);
        await Expect(reader.GetAsync(auditPath), HttpStatusCode.NotFound);
        await Expect(admin.GetAsync(evidencePath), HttpStatusCode.OK);
        Assert.Empty((await Json(reader, "/api/bir/grants")).GetProperty("items").EnumerateArray());
        await Db(async db => Assert.True(await db.Set<RegulatorReadAudit>().AnyAsync(x => x.GrantId == grant && x.Export && x.Count == 1)));
    }

    [PostgresFact]
    public async Task ReportingSettingsAreCompanyOwnedAndProductionRegulatorSignInIsDisabled()
    {
        using var owner = await BillingBuyer();
        var first = await PaidCompany(owner, "BIRSETTINGS");
        var second = await CreateCompany(owner, first.Subscriber, "BIROTHER");
        using var vendor = await ConnectorVendor(VendorRegulatorAccess.Manage);
        string Settings(Guid company) => $"/api/workspace/{first.Subscriber}/companies/{company}/reporting/settings";
        await Expect(vendor.GetAsync(Settings(first.Company)), HttpStatusCode.Forbidden);
        await Expect(Mutate(owner, Settings(first.Company), new { connectorVersion = -1 }, HttpMethod.Put), HttpStatusCode.BadRequest);
        await Expect(Mutate(owner, Settings(first.Company), new { connectorVersion = (int?)null }, HttpMethod.Put), HttpStatusCode.OK);
        var settings = await Json(owner, Settings(first.Company));
        Assert.Equal(first.Company, settings.GetProperty("setting").GetProperty("companyId").GetGuid());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await Json(owner, Settings(second))).GetProperty("setting").ValueKind);

        using var app = Host("Production");
        using var production = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.False((await Json(production, "/api/auth/bir/availability")).GetProperty("enabled").GetBoolean());
        await Expect(production.PostAsync("/api/auth/bir/login", null), HttpStatusCode.Forbidden);
    }
}
