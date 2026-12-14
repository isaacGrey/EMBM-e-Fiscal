using System.Text.Json;
using Embm.EFiscal.AccountingSuite;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.Reconciliation;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Connect;

internal static class AccountingSuiteJobs
{
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);

    public static async Task<IResult> Run(EfiscalDbContext db, DesktopAgentRegistration bridge, BridgeMessage message,
        ReconciliationEngine reconciliation, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var scope = from operation in db.SyncOperations
                    join entry in db.DocumentOutboxMessages on operation.Id equals entry.Id
                    join link in db.ExternalConnections on operation.ConnectionId equals link.Id
                    where operation.SubscriberId == bridge.SubscriberId && operation.CompanyId == bridge.CompanyId &&
                        operation.BridgeRegistrationId == bridge.Id && entry.SubscriberId == operation.SubscriberId &&
                        entry.CompanyId == operation.CompanyId && entry.Kind == "Accounting" && link.SubscriberId == operation.SubscriberId &&
                        link.CompanyId == operation.CompanyId && link.Version.State == "Published" && !link.Version.Connector.Disabled &&
                        link.Status == "Connected" && link.Authorization == "Authorized"
                    select new { op = operation, job = entry, connection = link };

        var action = message.Action;
        var work = message.Operation == BridgeProtocol.Claim
            ? await scope.Where(x => ((x.job.State == "Pending" || x.job.State == "RetryScheduled" || x.job.State == "VerifyPending") &&
                    x.job.AvailableAt <= now) || (x.job.State == "Processing" && x.job.LeaseUntil <= now))
                .OrderBy(x => x.job.AvailableAt).ThenBy(x => x.job.Id).FirstOrDefaultAsync(ct)
            : await scope.SingleOrDefaultAsync(x => x.op.Id == action!.Id && x.job.LeaseToken == action.Lease &&
                x.job.LeaseUntil > now && x.job.State == "Processing", ct);
        if (work is null) return await AccountingSuiteReconciliation.Run(db, bridge, message, reconciliation, now, ct);
        var (op, job, connection) = (work.op, work.job, work.connection);
        var document = await db.FiscalDocuments.AsNoTracking().Include(x => x.Snapshot).Include(x => x.Lines).SingleAsync(x =>
            x.SubscriberId == op.SubscriberId && x.CompanyId == op.CompanyId && x.Id == op.DocumentId, ct);
        var mapping = await db.MappingVersions.AsNoTracking().SingleAsync(x => x.SubscriberId == op.SubscriberId && x.CompanyId == op.CompanyId &&
            x.ProfileId == op.ProfileId && x.Number == op.MappingNumber && x.ConnectorVersionId == op.ConnectorVersionId, ct);
        var references = mapping.ReferenceSnapshot.Deserialize<SuiteInvoiceMapping>(BridgeProtocol.Json);
        var observation = AccountingSuiteBridge.References(bridge);
        var currentReferences = observation?.Invoice;
        var writeCapability = document.Type != "CreditMemo" || observation?.CreditMemo == true;
        var (source, pendingSource) = await FindSource(db, op, document, ct);
        var payload = document.DevelopmentFixture && mapping.Validated && mapping.ActivatedAt.HasValue && references is not null
            ? AccountingSuiteInvoice.ProviderPayload(document, references, source) : null;
        var processing = await db.DocumentProcessing.SingleAsync(x => x.SubscriberId == op.SubscriberId &&
            x.CompanyId == op.CompanyId && x.DocumentId == op.DocumentId, ct);

        if (action is null)
        {
            var verifyOnly = job.State == "VerifyPending";
            if (job.State == "Processing")
            {
                var expired = await db.SyncAttempts.SingleAsync(x => x.OperationId == op.Id && x.Number == job.Attempts, ct);
                expired.Status = "LeaseExpired";
                expired.CompletedAt = now;
            }
            var attempt = new SyncAttempt { SubscriberId = op.SubscriberId, CompanyId = op.CompanyId, OperationId = op.Id,
                Number = ++job.Attempts, MappingNumber = op.MappingNumber, StartedAt = now, Status = verifyOnly ? "VerifyOnly" : "Processing" };
            db.SyncAttempts.Add(attempt);
            if (pendingSource && op.BridgeWriteStage is null && job.Attempts < 10)
            {
                job.AvailableAt = now.AddSeconds(30);
                Finish(db, job, processing, attempt, now, "RetryScheduled", "SourceStillPending");
                return Results.NoContent();
            }
            if (payload is null || (!verifyOnly && (references?.References != currentReferences || !writeCapability) &&
                (op.BridgeWriteStage is null or "Draft")))
            {
                Finish(db, job, processing, attempt, now, "RequiresReview", "MappingReviewRequired");
                return Results.NoContent();
            }
            var stage = verifyOnly ? "Verify" : op.BridgeWriteStage ?? "New";
            job.LeaseToken = Guid.NewGuid();
            job.LeaseUntil = now + LeaseDuration;
            job.State = processing.Accounting = "Processing";
            return Results.Ok(new SuiteTask(op.Id, job.LeaseToken.Value, stage, op.BridgeDraftKey,
                BridgeProtocol.Entity(document.Type)!, payload.Value));
        }

        if (message.Operation == BridgeProtocol.Permit)
        {
            if (payload is null || action.Observation is not null || references?.References != currentReferences || !writeCapability)
                return ApiSupport.Problem(409, "The accounting mapping is unavailable");
            if (!await db.SyncAttempts.AnyAsync(x => x.OperationId == op.Id && x.Number == job.Attempts && x.Status == "Processing", ct))
                return ApiSupport.Problem(409, "The accounting attempt is read only");
            if (action.Step == "Create" && op.BridgeWriteStage is null)
                op.BridgeWriteStage = "Creating";
            else if (action.Step == "Post" && op.BridgeWriteStage == "Draft" && op.BridgeDraftKey.HasValue)
                op.BridgeWriteStage = "Posting";
            else return ApiSupport.Problem(409, "The accounting write step is unavailable");
            op.SubmittedAt ??= now;
            db.Audit("Accounting.AccountingSuite" + action.Step + "Authorized", subscriber: op.SubscriberId,
                target: op.DocumentId, company: op.CompanyId);
            return Results.NoContent();
        }

        var attemptRow = await db.SyncAttempts.SingleAsync(x => x.OperationId == op.Id && x.Number == job.Attempts, ct);
        var result = action.Observation;
        if (action.Step != "Readback" || result is null)
            return ApiSupport.Problem(400, "Supply an accounting readback result");
        if (result.Outcome == "Unavailable" && op.BridgeWriteStage is null && job.Attempts < 5)
        {
            job.AvailableAt = now.AddSeconds(30);
            Finish(db, job, processing, attemptRow, now, "RetryScheduled", "ReadbackUnavailable");
        }
        else if (result.Outcome is "Missing" or "Unavailable")
            Finish(db, job, processing, attemptRow, now, op.SubmittedAt.HasValue ? "UncertainExternalOutcome" : "RequiresReview", "ReadbackUnavailable");
        else if (result is not { Outcome: "Found", Key: { } key, Number: { Length: > 0 and <= 80 } number, Values: { } values } ||
            key == Guid.Empty || payload is null || op.BridgeWriteStage is null ||
            (op.BridgeDraftKey.HasValue && op.BridgeDraftKey != key) || !SuiteReadback.Matches(payload.Value, values))
            Finish(db, job, processing, attemptRow, now, "RequiresReview", "ExternalFinancialOrIdentityVariance");
        else if (result.Posted)
        {
            op.BridgeDraftKey = key;
            op.BridgeObservation = values;
            op.ConfirmedAt = now;
            op.BridgeWriteStage = "Posted";
            db.ExternalDocumentIdentities.Add(new ExternalDocumentIdentity
            {
                SubscriberId = op.SubscriberId, CompanyId = op.CompanyId, DocumentId = document.Id, OperationId = op.Id,
                ConnectionId = connection.Id, InternalNumber = document.Number, ExternalAccount = connection.ExternalAccountId,
                ExternalCompany = connection.ExternalResourceId, ExternalType = document.Type, ExternalId = key.ToString("N"),
                ExternalNumber = number, Status = "Posted", ConnectorVersionId = op.ConnectorVersionId, MappingNumber = op.MappingNumber,
                EvidenceHash = DocumentRules.Digest(values), SubmittedAt = op.SubmittedAt!.Value, ConfirmedAt = now
            });
            Finish(db, job, processing, attemptRow, now, "Synchronized", null, number);
        }
        else if (op.BridgeWriteStage == "Creating")
        {
            op.BridgeDraftKey = key;
            op.BridgeWriteStage = "Draft";
            job.AvailableAt = now;
            Finish(db, job, processing, attemptRow, now, "Pending", "DraftVerified", number);
            processing.Accounting = "Queued";
        }
        else
            Finish(db, job, processing, attemptRow, now, "UncertainExternalOutcome", "PostingUnconfirmed");
        return Results.NoContent();
    }

    internal static async Task<(SuiteSource? Source, bool Pending)> FindSource(EfiscalDbContext db, SyncOperation op,
        FiscalDocument document, CancellationToken ct)
    {
        if (document.SourceDocumentId is not Guid sourceId || document.Type is not ("SalesInvoice" or "CreditMemo")) return (null, false);
        var credit = document.Type == "CreditMemo";
        var identity = await db.ExternalDocumentIdentities.AsNoTracking().SingleOrDefaultAsync(x => x.SubscriberId == op.SubscriberId &&
            x.CompanyId == op.CompanyId && x.DocumentId == sourceId, ct);
        if (identity is null) return (null, true);
        if (identity.ConnectionId != op.ConnectionId || identity.Status != "Posted" ||
            identity.ExternalType != (credit ? "SalesInvoice" : "SalesOrder") ||
            !Guid.TryParseExact(identity.ExternalId, "N", out var externalSource)) return (null, false);
        var ids = document.Lines.Select(x => x.Id).ToArray();
        var allocations = await db.DocumentAllocations.AsNoTracking().Where(x => x.SubscriberId == op.SubscriberId &&
            x.CompanyId == op.CompanyId && x.Kind == (credit ? "CreditInvoice" : "InvoiceOrder") && ids.Contains(x.LineId) && x.SourceLineId.HasValue)
            .Select(x => new { x.LineId, Source = x.SourceLineId!.Value }).ToArrayAsync(ct);
        if (allocations.Length != ids.Length || allocations.Select(x => x.LineId).Distinct().Count() != ids.Length) return (null, false);
        var links = allocations.ToDictionary(x => x.LineId, x => x.Source);
        if (!credit) return (new SuiteSource(externalSource, links), false);

        var sourceInvoice = await db.FiscalDocuments.AsNoTracking().Where(x => x.SubscriberId == op.SubscriberId &&
            x.CompanyId == op.CompanyId && x.Id == sourceId && x.Type == "SalesInvoice")
            .Select(x => new { x.SourceDocumentId }).SingleOrDefaultAsync(ct);
        var observed = await db.SyncOperations.AsNoTracking().Where(x => x.Id == identity.OperationId && x.SubscriberId == op.SubscriberId &&
            x.CompanyId == op.CompanyId && x.DocumentId == sourceId).Select(x => x.BridgeObservation).SingleOrDefaultAsync(ct);
        return (sourceInvoice is not null && observed is { } original
            ? CreditSource(externalSource, links, original, sourceInvoice.SourceDocumentId.HasValue) : null, false);
    }

    internal static SuiteSource? CreditSource(Guid invoice, IReadOnlyDictionary<Guid, Guid> links, JsonElement original, bool fromOrder)
    {
        if (SpecImport.Get(original, "LineItems") is not { ValueKind: JsonValueKind.Array } lines) return null;
        var requested = links.Values.ToHashSet();
        var matched = new Dictionary<Guid, JsonElement>();
        foreach (var line in lines.EnumerateArray())
            if (ProviderKey(line, "LineID") is Guid id && requested.Contains(id) && !matched.TryAdd(id, line)) return null;

        var classes = matched.Values.Select(line => ProviderKey(line, "Class_Key")).Distinct().ToArray();
        if (matched.Count != requested.Count || classes.Length != 1) return null;

        Dictionary<Guid, SuiteOrderLine>? orderLines = null;
        if (fromOrder)
        {
            // AccountingSuite validates returns against the original invoice's order and order line.
            orderLines = new();
            foreach (var (id, line) in matched)
            {
                if (ProviderKey(line, "Order_Key") is not Guid order || ProviderKey(line, "OrderLineID") is not Guid orderLine)
                    return null;
                orderLines.Add(id, new SuiteOrderLine(order, orderLine));
            }
        }
        return new SuiteSource(invoice, links, ProviderKey(original, "Class_Key"), classes[0], orderLines);
    }

    private static Guid? ProviderKey(JsonElement value, string name) =>
        Guid.TryParse(SpecImport.Str(value, name), out var key) && key != Guid.Empty ? key : null;

    private static void Finish(EfiscalDbContext db, DocumentOutboxMessage job, DocumentProcessing processing, SyncAttempt attempt,
        DateTimeOffset now, string status, string? category, string? evidence = null)
    {
        job.State = processing.Accounting = attempt.Status = status;
        job.LeaseToken = null;
        job.LeaseUntil = null;
        attempt.CompletedAt = now;
        attempt.Category = category;
        attempt.Evidence = evidence;
        db.Audit("Accounting.AccountingSuite" + status, subscriber: job.SubscriberId, target: job.DocumentId, company: job.CompanyId);
    }
}
