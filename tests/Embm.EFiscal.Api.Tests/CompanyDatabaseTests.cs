using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed class CompanyDatabaseFactAttribute : FactAttribute
{
    public CompanyDatabaseFactAttribute()
    {
        if (new[] { "EFISCAL_TEST_DB", "EFISCAL_TEST_COMPANY_PROVISIONING", "EFISCAL_TEST_COMPANY_STORAGE" }
            .Any(name => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name))))
            Skip = "Configure dedicated loopback test database and company provisioning and storage roles.";
    }
}

public sealed partial class IdentityTenantTests
{
    [CompanyDatabaseFact]
    public async Task OnboardingProvisionsDistinctDatabasesAndKeepsRegistrationEvidenceSeparate()
    {
        var provisioning = Environment.GetEnvironmentVariable("EFISCAL_TEST_COMPANY_PROVISIONING")!;
        var storage = Environment.GetEnvironmentVariable("EFISCAL_TEST_COMPANY_STORAGE")!;
        foreach (var connection in new[] { provisioning, storage })
            Assert.Contains(new NpgsqlConnectionStringBuilder(connection).Host, new[] { "localhost", "::1", "127.0.0.1" });
        using var dedicated = _app.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CompanyStorage:Required"] = "true",
                ["ConnectionStrings:CompanyProvisioning"] = provisioning,
                ["ConnectionStrings:CompanyStorage"] = storage,
            })));
        using var existingVendor = await ConnectorVendor(TenantEndpoints.OnboardClients);
        var vendorEmail = (await Json(existingVendor, "/api/auth/me")).GetProperty("email").GetString();
        using var vendor = dedicated.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await Expect(Mutate(vendor, "/api/auth/vendor/login", new { email = vendorEmail, password = _password }), HttpStatusCode.NoContent);
        var a = await SeedSubscriber();
        var b = await SeedSubscriber();
        var firstInput = Form("AA") with { OperationId = Guid.NewGuid() };
        var secondInput = Form("BB") with { OperationId = Guid.NewGuid() };
        string Onboarding(Guid tenant) => $"/api/vendor/onboarding/{tenant}/companies";
        await Expect(Mutate(vendor, Onboarding(a.Tenant), Form("MISSING")), HttpStatusCode.BadRequest);
        var first = await RequestJson(vendor, Onboarding(a.Tenant), firstInput);
        var second = await RequestJson(vendor, Onboarding(b.Tenant), secondInput);
        Assert.True(first.GetProperty("databaseProvisioned").GetBoolean());
        Assert.True(second.GetProperty("databaseProvisioned").GetBoolean());
        var firstId = first.GetProperty("id").GetGuid();
        var secondId = second.GetProperty("id").GetGuid();
        Assert.Equal(firstId, (await RequestJson(vendor, Onboarding(a.Tenant), firstInput)).GetProperty("id").GetGuid());
        await Expect(Mutate(vendor, Onboarding(a.Tenant), firstInput with { Company = firstInput.Company with { Code = "CHANGED" } }),
            HttpStatusCode.Conflict);
        using var unavailable = dedicated.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:CompanyProvisioning"] = "" })));
        using var outageVendor = unavailable.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await Expect(Mutate(outageVendor, "/api/auth/vendor/login", new { email = vendorEmail, password = _password }), HttpStatusCode.NoContent);
        var interrupted = Form("INTERRUPTED") with { OperationId = Guid.NewGuid() };
        await Expect(Mutate(outageVendor, Onboarding(a.Tenant), interrupted), HttpStatusCode.ServiceUnavailable);
        await Db(async db => Assert.False(await db.Companies.AnyAsync(x => x.SubscriberId == a.Tenant && x.Code == "INTERRUPTED")));

        using var owner = dedicated.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await Login(owner, a.Email, _password);
        string Path(Guid tenant, Guid company) => $"/api/workspace/{tenant}/companies/{company}";
        var firstPath = Path(a.Tenant, firstId);
        await Expect(owner.GetAsync(Path(b.Tenant, secondId)), HttpStatusCode.NotFound);
        using var data = new MultipartFormDataContent();
        data.Add(new ByteArrayContent("%PDF-1.4\nSynthetic company evidence"u8.ToArray()), "file", "synthetic.pdf");
        var csrf = (await Json(owner, "/api/auth/csrf")).GetProperty("token").GetString()!;
        using var request = new HttpRequestMessage(HttpMethod.Post, firstPath + "/evidence");
        request.Headers.Add("X-EFiscal-CSRF", csrf);
        request.Content = data;
        using var uploaded = await owner.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        var evidence = await uploaded.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(evidence.GetProperty("id").GetGuid(), Assert.Single((await Json(owner, firstPath))
            .GetProperty("evidence").EnumerateArray()).GetProperty("id").GetGuid());
        var report = await Json(owner, firstPath + "/reporting/readiness");
        Assert.Equal(1, report.GetProperty("registrationEvidenceCount").GetInt32());

        var tables = new Dictionary<Guid, CompanyDatabaseBinding>();
        await Db(async db =>
        {
            Assert.False(await db.RegistrationEvidence.AnyAsync(x => x.CompanyId == firstId));
            foreach (var binding in await db.Set<CompanyDatabaseBinding>()
                         .Where(x => x.CompanyId == firstId || x.CompanyId == secondId).ToArrayAsync())
                tables.Add(binding.CompanyId, binding);
        });
        Assert.NotEqual(tables[firstId].DatabaseName, tables[secondId].DatabaseName);
        foreach (var (id, binding) in tables)
        {
            var settings = new NpgsqlConnectionStringBuilder(storage) { Database = binding.DatabaseName };
            await using var connection = new NpgsqlConnection(settings.ConnectionString);
            await connection.OpenAsync();
            await using var verify = new NpgsqlCommand("""
                SELECT current_database(), (SELECT company_id FROM efiscal_company.workspace),
                    (SELECT count(*) FROM efiscal_company.registration_evidence)
                """, connection);
            await using var result = await verify.ExecuteReaderAsync();
            Assert.True(await result.ReadAsync());
            Assert.Equal(binding.DatabaseName, result.GetString(0));
            Assert.Equal(id, result.GetGuid(1));
            Assert.Equal(id == firstId ? 1L : 0L, result.GetInt64(2));
            await result.DisposeAsync();
            await using var update = new NpgsqlCommand("DELETE FROM efiscal_company.registration_evidence", connection);
            var denied = await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }
    }
}
