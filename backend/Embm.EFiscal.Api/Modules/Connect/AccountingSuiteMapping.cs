using System.Text.Json;
using Embm.EFiscal.AccountingSuite;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.Connect.ConnectorRules;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed record SuiteMappingInput(Guid RegistrationId, Guid BranchId, Guid CustomerId, Guid ItemId, Guid UnitId,
    int ExpectedVersion, bool EnableAutomatic, string DocumentType);

internal static partial class ClientConnectEndpoints
{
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
        return Results.Ok(new { mapping = new { current.version, row.BranchId, row.CustomerId, row.ItemId, row.UnitId, automatic } });
    }

    private static async Task<IResult> ConfigureSuiteMapping(Guid subscriber, Guid company, SuiteMappingInput input,
        HttpContext http, EfiscalDbContext db, ConnectionRuntime runtime, CancellationToken ct)
    {
        if (!MockAccess(http) || !Grant(http).IsOwner || !Grant(http).Grants.Contains(Manage))
            return TenantAccess.Missing();
        var plan = await runtime.Plan(subscriber, ct);
        if (!await runtime.AccountingSuiteAllowed(Grant(http).Subscriber, plan, ct))
            return TenantAccess.Missing();
        var documentType = input.DocumentType;
        if (BridgeProtocol.Entity(documentType) is null) return ApiSupport.Invalid("documentType", "Select a supported document type.");
        var registration = await BridgeScope(db, subscriber, company).SingleOrDefaultAsync(x => x.Id == input.RegistrationId, ct);
        if (registration is null || !AccountingSuiteBridge.Installed(registration)) return TenantAccess.Missing();
        var observed = AccountingSuiteBridge.References(registration);
        if (AccountingSuiteBridge.Status(registration) != "Bound Read Only" || observed?.Invoice is not { Complete: true } references ||
            documentType == "CreditMemo" && !observed.CreditMemo)
            return Conflict("The bound bridge must report verified Sales Invoice references.");

        var ids = new[] { input.CustomerId, input.ItemId, input.UnitId };
        var records = await db.MasterRecords.AsNoTracking().Where(x => x.SubscriberId == subscriber &&
            x.CompanyId == company && ids.Contains(x.Id) && x.Active).Select(x => new { x.Id, x.Kind, x.Data }).ToArrayAsync(ct);
        if (!records.Any(x => x.Id == input.CustomerId && x.Kind == "customers") ||
            !records.Any(x => x.Id == input.ItemId && x.Kind == "items") ||
            !records.Any(x => x.Id == input.UnitId && x.Kind == "units") ||
            !await db.Branches.AnyAsync(x => x.SubscriberId == subscriber && x.CompanyId == company && x.Id == input.BranchId, ct))
            return ApiSupport.Invalid("mapping", "Choose an active company customer, item, unit and company branch.");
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
                ConnectorId = pinnedVersion.ConnectorId, ConnectorVersionId = pinnedVersion.Id, Name = "AccountingSuite Development",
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
            ReferenceSnapshot = Freeze(new SuiteInvoiceMapping(input.CustomerId, input.ItemId, input.UnitId, input.BranchId, references)),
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
