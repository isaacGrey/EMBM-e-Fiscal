using System.Text.Json;
using Embm.EFiscal.AccountingSuite;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Reconciliation;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Connect;

internal static class AccountingSuiteReconciliation
{
    internal const string Kind = "AccountingSuiteDocument";

    public static async Task<IResult> Run(EfiscalDbContext db, DesktopAgentRegistration bridge, BridgeMessage message,
        ReconciliationEngine engine, DateTimeOffset now, CancellationToken ct)
    {
        if (message.Operation == BridgeProtocol.Permit) return ApiSupport.Problem(409, "The accounting lease is unavailable");
        var jobs = from job in db.ReconciliationJobs
                   join op in db.SyncOperations on job.DocumentId equals (Guid?)op.DocumentId
                   where job.Kind == Kind && job.SubscriberId == bridge.SubscriberId && job.CompanyId == bridge.CompanyId &&
                       op.SubscriberId == job.SubscriberId && op.CompanyId == job.CompanyId && op.ConnectionId == job.ConnectionId &&
                       op.BridgeRegistrationId == bridge.Id && op.ConfirmedAt != null && op.BridgeDraftKey != null
                   select new { Job = job, Operation = op };
        var action = message.Action;
        var found = action is null
            ? await jobs.Where(x => x.Job.State == "Queued" && x.Job.AvailableAt <= now ||
                    x.Job.State == "Processing" && x.Job.LeaseUntil <= now).OrderBy(x => x.Job.AvailableAt).ThenBy(x => x.Job.Id).FirstOrDefaultAsync(ct)
            : await jobs.SingleOrDefaultAsync(x => x.Job.Id == action.Id && x.Job.State == "Processing" &&
                x.Job.Lease == action.Lease && x.Job.LeaseUntil > now, ct);
        if (found is null) return action is null ? Results.NoContent() : ApiSupport.Problem(409, "The accounting lease is unavailable");
        var (row, operation) = (found.Job, found.Operation);
        var link = await db.ExternalConnections.AsNoTracking().Include(x => x.Version).ThenInclude(x => x.Connector)
            .SingleAsync(x => x.SubscriberId == row.SubscriberId && x.CompanyId == row.CompanyId && x.Id == row.ConnectionId, ct);
        if (link.Version.Connector.Disabled || link.Status != "Connected" || link.Authorization != "Authorized")
            return ApiSupport.Problem(409, "The accounting connection is unavailable");
        var document = await db.FiscalDocuments.AsNoTracking().Include(x => x.Lines).Include(x => x.Snapshot)
            .SingleAsync(x => x.Id == row.DocumentId && x.SubscriberId == row.SubscriberId && x.CompanyId == row.CompanyId, ct);
        var revision = await db.MappingVersions.AsNoTracking().SingleAsync(x => x.SubscriberId == row.SubscriberId &&
            x.CompanyId == row.CompanyId && x.ProfileId == operation.ProfileId && x.Number == operation.MappingNumber, ct);
        var references = revision.ReferenceSnapshot.Deserialize<SuiteInvoiceMapping>(BridgeProtocol.Json)!;
        var (source, _) = await AccountingSuiteJobs.FindSource(db, operation, document, ct);
        var payload = AccountingSuiteInvoice.ProviderPayload(document, references, source);
        if (action is null && payload.HasValue)
        {
            row.Lease = Guid.NewGuid();
            row.LeaseUntil = now.AddMinutes(2);
            row.State = "Processing";
            row.Attempts++;
            return Results.Ok(new SuiteTask(row.Id, row.Lease.Value, "Verify", operation.BridgeDraftKey,
                BridgeProtocol.Entity(document.Type)!, payload.Value));
        }
        if (action is not null && (action.Step != "Readback" || action.Observation is null))
            return ApiSupport.Problem(400, "Supply an accounting readback result");
        var policy = row.CoverageId is Guid coverageId ? await Coverage.For(db, row.SubscriberId, row.CompanyId)
            .AsNoTracking().SingleAsync(x => x.Id == coverageId, ct) : null;
        var check = await engine.BridgeDocument(link, policy, document, operation, row.Id, payload,
            action?.Observation ?? new("Unavailable"), ct);
        row.Lease = null;
        row.LeaseUntil = null;
        row.CompletedAt = now;
        row.State = check.Retrieval == "Complete" ? "Completed" : "Failed";
        row.Failure = row.State == "Failed" ? check.Retrieval : null;
        db.Audit("Reconciliation.AccountingSuiteReadback", subscriber: row.SubscriberId, target: document.Id, company: row.CompanyId);
        return Results.NoContent();
    }
}
