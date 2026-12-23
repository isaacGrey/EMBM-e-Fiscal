using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.AccountingSuite;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed class AccountingRouting(EfiscalDbContext db, ConnectionRuntime runtime)
{
    public static readonly string[] Scenarios = ["Normal", "Transient", "TimeoutAfterWrite", "UncertainAfterWrite", "Variance"];

    public async Task Pin(FiscalDocument document, DocumentOutboxMessage message, DocumentProcessing state, bool automatic, CancellationToken ct)
    {
        if (!document.DevelopmentFixture) return;
        var windows = db.SyncDestinationWindows.AsNoTracking().Where(x => x.SubscriberId == document.SubscriberId &&
            x.CompanyId == document.CompanyId && x.DocumentType == document.Type && (x.BranchId == null || x.BranchId == document.BranchId));
        MappingProfile profile;
        string scenario;
        if (await windows.AnyAsync(ct))
        {
            var window = await windows.Include(x => x.Profile).ThenInclude(x => x.Connection)
                .SingleOrDefaultAsync(x => x.ApprovedAt <= document.CommittedAt && x.Start <= document.Date &&
                    (x.End == null || x.End >= document.Date), ct);
            if (window is null || automatic && !window.Automatic) { Update("NotConfigured"); return; }
            profile = window.Profile;
            scenario = "Normal";
        }
        else
        {
            var route = await db.SyncDestinations.AsNoTracking().Include(x => x.Profile).ThenInclude(x => x.Connection)
                .Where(x => x.SubscriberId == document.SubscriberId && x.CompanyId == document.CompanyId && x.DocumentType == document.Type
                    && (x.BranchId == null || x.BranchId == document.BranchId))
                .OrderByDescending(x => x.BranchId.HasValue).FirstOrDefaultAsync(ct);
            if (route is null) return;
            if (!route.Enabled || automatic && !route.Automatic) { Update("NotConfigured"); return; }
            profile = route.Profile;
            scenario = route.Scenario;
        }
        if (profile.Disabled || profile.ActiveVersion is not int number) { Update("AwaitingMapping"); return; }
        if (profile.Connection.ExternalAccountId is { } account && Guid.TryParseExact(account, "N", out var registrationId) &&
            await db.Connectors.AnyAsync(x => x.Id == profile.Connection.ConnectorId && x.Code == AccountingSuiteRegistration.Code, ct))
        {
            if (!await IntegrationRequests.Allowed(db, document.SubscriberId, document.CompanyId, AccountingSuiteRegistration.Code, ct))
            { Update("AwaitingConnection"); return; }
            var bridge = await db.DesktopAgentRegistrations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == registrationId &&
                x.SubscriberId == document.SubscriberId && x.CompanyId == document.CompanyId && x.RevokedAt == null, ct);
            if (BridgeProtocol.Entity(document.Type) is null ||
                bridge?.BoundResourceId?.ToString("N") != profile.Connection.ExternalResourceId)
            { Update("AwaitingConnection"); return; }
            db.SyncOperations.Add(new SyncOperation { Id = message.Id, SubscriberId = document.SubscriberId, CompanyId = document.CompanyId,
                DocumentId = document.Id, ConnectionId = profile.ConnectionId, ConnectorVersionId = profile.Connection.ConnectorVersionId,
                ProfileId = profile.Id, MappingNumber = number, BridgeRegistrationId = registrationId });
            message.State = "Pending";
            message.AvailableAt = DateTimeOffset.UtcNow;
            state.Accounting = "Queued";
            return;
        }
        var provider = await runtime.Active(document.SubscriberId, document.CompanyId, profile.ConnectionId, [profile.Operation], false, ct);
        if (provider is null || provider.Connection.ResourceType != "CompanyFile" || provider.Connection.BranchId is Guid branch && branch != document.BranchId)
        { Update("AwaitingConnection"); return; }
        if (!await ClientConnectEndpoints.Versions(db, profile).AnyAsync(x => x.Number == number && x.Validated &&
            x.ConnectorVersionId == profile.Connection.ConnectorVersionId && x.ActivatedAt != null, ct))
        { Update("AwaitingMapping"); return; }
        var response = await db.MappingProfiles.AsNoTracking().SingleOrDefaultAsync(x => x.SubscriberId == document.SubscriberId &&
            x.CompanyId == document.CompanyId && x.ConnectionId == profile.ConnectionId && x.DocumentType == document.Type
            && x.Direction == FieldMapper.Response && x.ActiveVersion != null && !x.Disabled, ct);
        db.SyncOperations.Add(new SyncOperation { Id = message.Id, SubscriberId = document.SubscriberId, CompanyId = document.CompanyId,
            DocumentId = document.Id, ConnectionId = profile.ConnectionId, ConnectorVersionId = profile.Connection.ConnectorVersionId,
            ProfileId = profile.Id, MappingNumber = number, Scenario = scenario,
            ResponseProfileId = response?.Id, ResponseMappingNumber = response?.ActiveVersion });
        message.State = "Pending";
        message.AvailableAt = DateTimeOffset.UtcNow;
        state.Accounting = "Queued";

        void Update(string status) { message.State = status; state.Accounting = status; }
    }
}

