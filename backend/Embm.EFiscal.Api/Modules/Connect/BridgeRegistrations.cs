using System.Text.Json;
using System.Text.Json.Serialization;
using Embm.EFiscal.AccountingSuite;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.Connect.ConnectorRules;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed record BridgeRegistrationInput(string? PublicKeyFingerprint, string? AgentVersion, BridgeAdapterInput[]? InstalledAdapters)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

internal sealed record BridgeAdapterInput(string? Code, string? Version)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }
}

internal static class AccountingSuiteRegistration
{
    internal const string Code = "accountingsuite";
    internal const string ActiveScope = "\"RevokedAt\" IS NULL AND \"InstalledAdapters\" @> '[{\"code\":\"accountingsuite\"}]'::jsonb";
    internal const string SubscriberIndex = "UX_AccountingSuiteBridge_ActiveSubscriber";
    internal const string KeyIndex = "UX_AccountingSuiteBridge_ActiveKey";
    internal const string ConflictMessage = "Only one AccountingSuite bridge registration is allowed per subscriber. Use an available key.";

    internal static bool InPlan(Modules.Billing.PlanVersion? plan) => plan is { ConnectorLimit: > 0 } &&
        plan.Integrations.Contains(Code) && plan.ConnectorCategories.Contains("Accounting");
}

internal static partial class ClientConnectEndpoints
{
    private static void MapBridge(RouteGroupBuilder group)
    {
        group.MapGet("/bridge/registrations", ListBridges).AddEndpointFilter(Access(Manage));
        group.MapPost("/bridge/registrations", RegisterBridge).AddEndpointFilter(Access(Manage, true));
        group.MapPost("/bridge/registrations/{id:guid}/revoke", RevokeBridge).AddEndpointFilter(Access(Manage, true));
        group.MapPost("/bridge/registrations/{id:guid}/bind-resource", BindBridgeResource).AddEndpointFilter(Access(Manage, true));
    }

    private static IQueryable<DesktopAgentRegistration> BridgeScope(EfiscalDbContext db, Guid subscriber, Guid company) =>
        db.DesktopAgentRegistrations.Where(x => x.SubscriberId == subscriber && x.CompanyId == company);

    private static async Task<IResult> ListBridges(Guid subscriber, Guid company, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (!MockAccess(http)) return TenantAccess.Missing();
        var registrations = await BridgeScope(db, subscriber, company).AsNoTracking()
            .OrderByDescending(x => x.RegisteredAt).Take(100).ToArrayAsync(ct);
        var approved = await IntegrationRequests.Allowed(db, subscriber, company, AccountingSuiteRegistration.Code, ct);
        return Results.Ok(new { items = registrations.Where(row => approved || !AccountingSuiteBridge.Installed(row)).Select(BridgeView),
            runtimeAvailable = false, readOnlyBridgeAvailable = true });
    }

    private static async Task<IResult> RegisterBridge(Guid subscriber, Guid company, BridgeRegistrationInput input, HttpContext http,
        EfiscalDbContext db, ConnectionRuntime runtime, CancellationToken ct)
    {
        if (!MockAccess(http)) return TenantAccess.Missing();
        Require(input.Extra is not { Count: > 0 }, "Supply bridge registration metadata only.");
        var fingerprint = SpecImport.Text(input.PublicKeyFingerprint, 64).ToUpperInvariant();
        var version = SpecImport.Text(input.AgentVersion, 45);
        Require(fingerprint.Length == 64 && fingerprint.All(char.IsAsciiHexDigit) && version != "",
            "Supply a SHA-256 public-key fingerprint and an agent version.");
        Require((input.InstalledAdapters?.Length ?? 0) <= 20, "At most 20 adapter declarations are supported.");
        var adapters = (input.InstalledAdapters ?? []).Select(adapter =>
        {
            if (adapter is null) throw new ConnectorInputError("Supply an adapter code and version.");
            Require(adapter.Extra is not { Count: > 0 }, "Supply an adapter code and version only.");
            var code = Code(adapter.Code);
            var adapterVersion = SpecImport.Text(adapter.Version, 45);
            Require(adapterVersion != "", "Supply an adapter version.");
            return new { code, version = adapterVersion };
        }).ToArray();
        Require(adapters.Select(x => x.code).Distinct().Count() == adapters.Length, "Adapter codes must be unique.");
        if (adapters.Any(x => x.code == AccountingSuiteRegistration.Code) &&
            (!Grant(http).IsOwner || !await runtime.AccountingSuiteAllowed(Grant(http).Subscriber, company, await runtime.Plan(subscriber, ct), ct)))
            return TenantAccess.Missing();
        var scope = BridgeScope(db, subscriber, company);
        if (await scope.AnyAsync(x => x.PublicKeyFingerprint == fingerprint, ct))
            return Conflict("This key fingerprint already has a registration for the company.");
        if (await scope.CountAsync(x => !x.RevokedAt.HasValue, ct) >= 10)
            return Conflict("This company has ten pending registrations.");
        var row = new DesktopAgentRegistration { SubscriberId = subscriber, CompanyId = company,
            PublicKeyFingerprint = fingerprint, AgentVersion = version, InstalledAdapters = Freeze(adapters) };
        db.DesktopAgentRegistrations.Add(row);
        db.Audit("Connections.BridgeRegistrationCreated", http.UserId(), subscriber, row.Id);
        return Results.Created("/api/workspace/" + subscriber + "/companies/" + company + "/connect/bridge/registrations", BridgeView(row));
    }

    private static async Task<IResult> RevokeBridge(Guid subscriber, Guid company, Guid id, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (!MockAccess(http)) return TenantAccess.Missing();
        var row = await BridgeScope(db, subscriber, company).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null) return TenantAccess.Missing();
        if (row.InstalledAdapters.EnumerateArray().Any(adapter => SpecImport.Str(adapter, "code") == AccountingSuiteRegistration.Code) &&
            !Grant(http).IsOwner) return TenantAccess.Missing();
        if (row.RevokedAt is null)
        {
            row.RevokedAt = DateTimeOffset.UtcNow;
            var account = id.ToString("N");
            var connections = await db.ExternalConnections.Where(x => x.SubscriberId == subscriber && x.CompanyId == company &&
                x.ExternalAccountId == account && x.Version.Connector.Code == AccountingSuiteRegistration.Code).ToArrayAsync(ct);
            foreach (var connection in connections)
            {
                connection.Status = "Disconnected";
                connection.Authorization = "Revoked";
            }
            db.Audit("Connections.BridgeRegistrationRevoked", http.UserId(), subscriber, row.Id);
        }
        return Results.Ok(BridgeView(row));
    }

    private static async Task<IResult> BindBridgeResource(Guid subscriber, Guid company, Guid id, BridgeResource input,
        HttpContext http, EfiscalDbContext db, ConnectionRuntime runtime, CancellationToken ct)
    {
        if (!MockAccess(http) || !Grant(http).IsOwner ||
            !await runtime.AccountingSuiteAllowed(Grant(http).Subscriber, company, await runtime.Plan(subscriber, ct), ct))
            return TenantAccess.Missing();
        var row = await BridgeScope(db, subscriber, company).SingleOrDefaultAsync(x => x.Id == id && x.RevokedAt == null, ct);
        if (row is null || !AccountingSuiteBridge.Installed(row)) return TenantAccess.Missing();
        if (!AccountingSuiteBridge.Fresh(row) || input.ResourceId == Guid.Empty ||
            input.ResourceId != row.ObservedResourceId || input.Schema != row.ObservedSchema)
            return Conflict("The agent must report the selected resource and schema before binding.");
        if (row.BoundAt is not null)
            return row.BoundResourceId == input.ResourceId && row.BoundSchema == input.Schema
                ? Results.Ok(BridgeView(row)) : Conflict("Revoke and re-enroll the bridge to replace its binding.");
        row.BoundResourceId = input.ResourceId;
        row.BoundSchema = input.Schema;
        row.BoundAt = DateTimeOffset.UtcNow;
        db.Audit("Connections.BridgeResourceBound", http.UserId(), subscriber, row.Id, company);
        return Results.Ok(BridgeView(row));
    }

    private static object BridgeView(DesktopAgentRegistration row) => new
    {
        row.Id, row.PublicKeyFingerprint, row.AgentVersion, row.InstalledAdapters, row.RegisteredAt, row.LastHeartbeatAt,
        row.RevokedAt, row.ObservedResourceId, row.ObservedSchema, row.BoundResourceId, row.BoundSchema, row.BoundAt,
        invoiceReferencesAvailable = AccountingSuiteBridge.References(row)?.Invoice is not null && AccountingSuiteBridge.Fresh(row),
        creditMemoAvailable = AccountingSuiteBridge.References(row)?.CreditMemo == true && AccountingSuiteBridge.Fresh(row),
        classMappingRequired = AccountingSuiteBridge.References(row)?.Invoice.HasClass == true && AccountingSuiteBridge.Fresh(row),
        status = AccountingSuiteBridge.Status(row)
    };
}

