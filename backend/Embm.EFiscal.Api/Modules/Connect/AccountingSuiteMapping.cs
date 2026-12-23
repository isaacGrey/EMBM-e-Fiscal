using System.Text.Json;
using Embm.EFiscal.AccountingSuite;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.Connect.ConnectorRules;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed record SuiteMappingInput(Guid RegistrationId, Guid BranchId, Guid CustomerId, Guid ItemId, Guid UnitId,
    int ExpectedVersion, bool EnableAutomatic, string DocumentType, Guid? ClassId = null);

internal static partial class ClientConnectEndpoints
{
    private sealed record SuiteRouteStatus(string DocumentType, bool Automatic);
    private sealed record SuiteConnectionStatus(string Status, SuiteRouteStatus[] Documents);

    private static async Task<SuiteConnectionStatus?> SuiteConnection(EfiscalDbContext db, Guid subscriber, Guid company, CancellationToken ct)
    {
        var registrations = await BridgeScope(db, subscriber, company).AsNoTracking()
            .Where(row => row.RevokedAt == null).ToArrayAsync(ct);
        var bridge = registrations.SingleOrDefault(AccountingSuiteBridge.Installed);
        if (bridge is null) return null;
        var bridgeStatus = AccountingSuiteBridge.Status(bridge);
        if (bridgeStatus != "Bound Read Only")
            return new(bridgeStatus, []);

        var account = bridge.Id.ToString("N");
        var resource = bridge.BoundResourceId!.Value.ToString("N");
        var routes = await (from route in db.SyncDestinations.AsNoTracking()
            join revision in db.MappingVersions.AsNoTracking()
                on new { route.SubscriberId, route.CompanyId, route.ProfileId, Number = route.Profile.ActiveVersion }
                equals new { revision.SubscriberId, revision.CompanyId, revision.ProfileId, Number = (int?)revision.Number }
            where route.SubscriberId == subscriber && route.CompanyId == company && route.Enabled &&
                !route.Profile.Disabled && route.Profile.Direction == FieldMapper.Outbound && revision.Validated &&
                revision.ActivatedAt.HasValue && revision.ConnectorVersionId == route.Profile.Connection.ConnectorVersionId &&
                route.Profile.Connection.ExternalAccountId == account && route.Profile.Connection.ExternalResourceId == resource &&
                route.Profile.Connection.Status == "Connected" && route.Profile.Connection.Authorization == "Authorized" &&
                route.Profile.Connection.Version.State == "Published" && !route.Profile.Connection.Version.Connector.Disabled &&
                route.Profile.Connection.Version.Connector.Code == AccountingSuiteRegistration.Code
            orderby route.DocumentType
            select new { route.DocumentType, route.Automatic, revision.ReferenceSnapshot,
                requireClass = db.Branches.Any(b => b.SubscriberId == subscriber && b.CompanyId == company && b.Id == route.BranchId && b.RequireClass) })
            .ToArrayAsync(ct);

        var observed = AccountingSuiteBridge.References(bridge);
        var ready = routes.Where(route =>
        {
            var mapping = route.ReferenceSnapshot.Deserialize<SuiteInvoiceMapping>(BridgeProtocol.Json);
            return observed?.Invoice is { Complete: true } invoice &&
                (route.DocumentType != "CreditMemo" || observed.CreditMemo) &&
                mapping is not null && mapping.References == invoice &&
                (!(route.requireClass || invoice.HasClass) || mapping.ClassId.HasValue);
        }).Select(route => new SuiteRouteStatus(route.DocumentType, route.Automatic)).ToArray();
        return new(ready.Length > 0 ? "Connected" : routes.Length > 0 ? "Mapping Review Required" : "Awaiting Mapping", ready);
    }

    private static async Task<IResult> ViewSuiteMapping(Guid subscriber, Guid company, Guid registrationId, string documentType, HttpContext http,
        EfiscalDbContext db, CancellationToken ct)
    {
        if (!MockAccess(http) || !Grant(http).IsOwner || !Grant(http).Grants.Contains(Manage)) return TenantAccess.Missing();
        if (BridgeProtocol.Entity(documentType) is null) return ApiSupport.Invalid("documentType", "Select a supported document type.");
        var account = registrationId.ToString("N");
        var current = await db.MappingProfiles.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company &&
            x.Direction == FieldMapper.Outbound && x.DocumentType == documentType && x.Connection.ExternalAccountId == account &&
            x.Connection.Version.Connector.Code == AccountingSuiteRegistration.Code && x.ActiveVersion.HasValue)
            .Select(x => new { profileId = x.Id, version = x.ActiveVersion!.Value }).SingleOrDefaultAsync(ct);
        if (current is null) return Results.Ok(new { mapping = (object?)null });
        var revision = await db.MappingVersions.AsNoTracking().SingleAsync(x =>
            x.SubscriberId == subscriber && x.CompanyId == company && x.ProfileId == current.profileId && x.Number == current.version, ct);
        var row = revision.ReferenceSnapshot.Deserialize<SuiteInvoiceMapping>(BridgeProtocol.Json)!;
        var automatic = await db.SyncDestinations.AsNoTracking().AnyAsync(x => x.SubscriberId == subscriber &&
            x.CompanyId == company && x.ProfileId == current.profileId && x.Automatic && x.Enabled, ct);
        return Results.Ok(new { mapping = new { current.version, row.BranchId, row.CustomerId, row.ItemId, row.UnitId, row.ClassId, automatic } });
    }

    private static async Task<IResult> ConfigureSuiteMapping(Guid subscriber, Guid company, SuiteMappingInput input,
        HttpContext http, EfiscalDbContext db, ConnectionRuntime runtime, CancellationToken ct)
    {
        if (!MockAccess(http) || !Grant(http).IsOwner || !Grant(http).Grants.Contains(Manage))
            return TenantAccess.Missing();
        var plan = await runtime.Plan(subscriber, ct);
        if (!await runtime.AccountingSuiteAllowed(Grant(http).Subscriber, company, plan, ct))
            return TenantAccess.Missing();
        var documentType = input.DocumentType;
        if (BridgeProtocol.Entity(documentType) is null) return ApiSupport.Invalid("documentType", "Select a supported document type.");
        var registration = await BridgeScope(db, subscriber, company).SingleOrDefaultAsync(x => x.Id == input.RegistrationId, ct);
        if (registration is null || !AccountingSuiteBridge.Installed(registration)) return TenantAccess.Missing();
        var observed = AccountingSuiteBridge.References(registration);
        if (AccountingSuiteBridge.Status(registration) != "Bound Read Only" || observed?.Invoice is not { Complete: true } references ||
            documentType == "CreditMemo" && !observed.CreditMemo)
            return Conflict("The bound bridge must report verified Sales Invoice references.");

        var branch = await db.Branches.AsNoTracking().SingleOrDefaultAsync(x => x.SubscriberId == subscriber &&
            x.CompanyId == company && x.Id == input.BranchId, ct);
        var ids = new Guid?[] { input.CustomerId, input.ItemId, input.UnitId, input.ClassId }.OfType<Guid>().ToArray();
        var records = await db.MasterRecords.AsNoTracking().Where(x => x.SubscriberId == subscriber &&
            x.CompanyId == company && ids.Contains(x.Id) && x.Active).Select(x => new { x.Id, x.Kind, x.Data }).ToArrayAsync(ct);
        if (!records.Any(x => x.Id == input.CustomerId && x.Kind == "customers") ||
            !records.Any(x => x.Id == input.ItemId && x.Kind == "items") ||
            !records.Any(x => x.Id == input.UnitId && x.Kind == "units") || branch is null)
            return ApiSupport.Invalid("mapping", "Choose an active company customer, item, unit and company branch.");
        if ((branch.RequireClass || references.HasClass) && input.ClassId is null)
            return ApiSupport.Invalid("classId", "Select the eFiscal Class that matches the approved AccountingSuite control.");
        if (input.ClassId.HasValue && (!records.Any(x => x.Id == input.ClassId && x.Kind == "dimensions" &&
            SpecImport.Str(x.Data, "dimensionType") == "Class") || references.HeaderClass is null || references.LineClass is null))
            return ApiSupport.Invalid("classId", "Use an active company Class and a posted AccountingSuite control with header and line Classes.");
        if (documentType == "CreditMemo" && !records.Any(x => x.Id == input.ItemId && SpecImport.Str(x.Data, "itemType") == "Services"))
            return ApiSupport.Invalid("itemId", "This AccountingSuite Credit Memo mapping supports service items.");

        var pinnedVersion = await runtime.Catalog().AsNoTracking().SingleOrDefaultAsync(x =>
            x.Connector.Code == AccountingSuiteRegistration.Code && !x.Connector.Disabled, ct);
        if (pinnedVersion is null) return Conflict("The AccountingSuite connector definition is unavailable.");
        var resource = registration.BoundResourceId!.Value.ToString("N");
        var account = registration.Id.ToString("N");
        var link = await db.ExternalConnections.SingleOrDefaultAsync(x => x.SubscriberId == subscriber && x.CompanyId == company &&
            x.ExternalAccountId == account && x.ExternalResourceId == resource, ct);
        if (link is not null && (link.ConnectorVersionId != pinnedVersion.Id || link.BranchId != input.BranchId))
            return Conflict("Select the branch and connector revision already assigned to this bridge binding.");
        var route = await db.SyncDestinations.Include(x => x.Profile).SingleOrDefaultAsync(x => x.SubscriberId == subscriber &&
            x.CompanyId == company && x.BranchId == input.BranchId && x.DocumentType == documentType, ct);
        if (route is not null && route.Enabled && route.Profile.ConnectionId != link?.Id ||
            await db.SyncDestinationWindows.AnyAsync(x => x.SubscriberId == subscriber && x.CompanyId == company &&
                (x.BranchId == null || x.BranchId == input.BranchId) && x.DocumentType == documentType, ct))
            return Conflict("Resolve the conflicting accounting destination before activating this mapping.");

        var profile = link is null ? null : await db.MappingProfiles.SingleOrDefaultAsync(x => x.SubscriberId == subscriber &&
            x.CompanyId == company && x.ConnectionId == link.Id && x.Direction == FieldMapper.Outbound && x.DocumentType == documentType, ct);
        var last = profile is null ? 0 : await db.MappingVersions.Where(x => x.SubscriberId == subscriber && x.CompanyId == company &&
            x.ProfileId == profile.Id).MaxAsync(x => (int?)x.Number, ct) ?? 0;
        if (last != input.ExpectedVersion) return Conflict("Reload the current mapping revision before approving another revision.");
        var actor = http.UserId();
        if (link is null)
        {
            if (plan is not null && await db.ExternalConnections.CountAsync(x => x.SubscriberId == subscriber && x.Status != "Disconnected", ct) >= plan.ConnectorLimit)
                return Conflict("The subscriber’s connection allowance has been reached.");
            link = new ExternalConnection { SubscriberId = subscriber, CompanyId = company, BranchId = input.BranchId,
                ConnectorId = pinnedVersion.ConnectorId, ConnectorVersionId = pinnedVersion.Id, Name = "AccountingSuite",
                ExternalAccountId = account, ExternalResourceId = resource, ExternalResourceName = "Bound Windows infobase",
                ResourceType = "CompanyFile", Status = "Connected", CreatedBy = actor };
            var credential = new ConnectionCredential { Id = link.CredentialReference, SubscriberId = subscriber, CompanyId = company };
            runtime.Rotate(link, credential);
            db.ConnectionCredentials.Add(credential);
            await db.SaveChangesAsync(ct);
            db.ExternalConnections.Add(link);
        }
        if (profile is null)
        {
            profile = new MappingProfile { SubscriberId = subscriber, CompanyId = company, ConnectionId = link.Id,
                Name = documentType switch { "SalesInvoice" => "AccountingSuite Sales Invoice", "SalesOrder" => "AccountingSuite Sales Order", _ => "AccountingSuite Credit Memo" },
                DocumentType = documentType, Direction = FieldMapper.Outbound, Operation = documentType + "Create" };
            db.MappingProfiles.Add(profile);
        }
        var number = last + 1;
        profile.ActiveVersion = number;
        profile.Disabled = false;
        link.MappingVersion = number;
        link.MappingStatus = "Validated";
        link.LastSuccessfulTest = registration.LastHeartbeatAt;
        db.MappingVersions.Add(new MappingVersion { SubscriberId = subscriber, CompanyId = company, ProfileId = profile.Id,
            ConnectorVersionId = pinnedVersion.Id, Number = number, Rules = Freeze(Array.Empty<object>()),
            ReferenceSnapshot = Freeze(new SuiteInvoiceMapping(input.CustomerId, input.ItemId, input.UnitId, input.BranchId, references, input.ClassId)),
            Validated = true, Validation = Freeze(new { contract = AccountingSuiteInvoice.Version, schema = registration.BoundSchema }),
            ActivatedAt = DateTimeOffset.UtcNow, ActorId = actor });
        if (route is null)
        {
            route = new SyncDestination { SubscriberId = subscriber, CompanyId = company, BranchId = input.BranchId, DocumentType = documentType };
            db.SyncDestinations.Add(route);
        }
        route.ProfileId = profile.Id;
        route.Enabled = true;
        route.Automatic = input.EnableAutomatic;
        route.Scenario = "Normal";
        db.Audit("Accounting.AccountingSuiteMappingApproved", actor, subscriber, profile.Id, company);
        return Results.Ok(new { connectionId = link.Id, profileId = profile.Id, mappingVersion = number, route.Automatic });
    }
}
