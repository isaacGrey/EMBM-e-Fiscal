using System.Globalization;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Billing;
using Embm.EFiscal.Api.Modules.Connect;
using Embm.EFiscal.Api.Modules.CompanyConfiguration;
using Embm.EFiscal.Api.Modules.Identity;
using Embm.EFiscal.Api.Modules.Reporting;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.MasterData.MasterRegistry;
using static Embm.EFiscal.Api.Modules.Documents.DocumentRules;

namespace Embm.EFiscal.Api.Modules.Documents;

internal sealed class CommitmentConflict(string message) : Exception(message);

internal sealed class DocumentCommitService(EfiscalDbContext db, DocumentAssembly assembly, DocumentSettings settings,
    CreditEngine credits, DocumentRelationships relationships, IWebHostEnvironment environment, AccountingRouting routing,
    DevelopmentMailPolicy mail, CompanySmtp smtp, IConfiguration configuration)
{
    public bool LocalFixture(TenantGrant access) => environment.IsDevelopment() && access.Subscriber.DevelopmentFixture;
    public bool PlatformManagedIssuance(TenantGrant access) => !access.Subscriber.DevelopmentFixture &&
        RegulatoryEligibility.PlatformManagesIssuance(environment, configuration);

    public async Task<bool> CanCommit(string type, DocumentAccess access, Guid? branch, DateOnly? date, CancellationToken ct)
    {
        if (access.Company.ArchivedAt is not null) return false;
        if (SalesOrder(type) || LocalFixture(access.Grant)) return true;
        return branch is not null && (PlatformManagedIssuance(access.Grant) ||
            await HasDocumentedProductionAuthorization(type, access, branch.Value, date, ct));
    }

    internal async Task<bool> HasDocumentedProductionAuthorization(string type, DocumentAccess access, Guid branch, DateOnly? date,
        CancellationToken ct)
    {
        if (!environment.IsProduction() || access.Grant.Subscriber.DevelopmentFixture ||
            string.IsNullOrWhiteSpace(configuration[RegulatoryEligibility.IssuanceApproval])) return false;
        var today = RegulatoryEligibility.ManilaDate();
        var permit = type == "SalesInvoice"
            ? await InvoicePermits.Current(db, access.Company.SubscriberId, access.Company.Id, ct, branch, companyFallback: true)
            : null;
        return await RegulatoryEligibility.CanIssue(db, access.Company.SubscriberId, access.Company.Id, branch,
            type, date ?? today, today, permit?.PermitNumber, ct);
    }
    public bool CanDeliverLocally(string? email) => mail.Available && mail.AcceptsAddress(email);

    internal async Task<bool> SenderReady(FiscalDocument doc, DeliveryStamp delivery, CancellationToken ct) =>
        delivery.Sender is { Provider: "platform" } sender
            ? doc.DevelopmentFixture && TemplateRules.ValidateSender(sender) is null && CanDeliverLocally(sender.SenderEmail)
            : await smtp.Ready(doc.SubscriberId, doc.CompanyId, delivery.SenderRevision, delivery.Sender, ct);
    public async Task<long> Balance(Guid subscriber, CancellationToken ct)
    {
        var wallet = await db.CreditWallets.AsNoTracking().Where(x => x.SubscriberId == subscriber).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct);
        return wallet.HasValue ? await credits.Available(wallet.Value, DateTimeOffset.UtcNow, ct) : 0;
    }

    public async Task<ManualBillingTerm?> MeteredTerms(TenantGrant access, string type, CancellationToken ct)
    {
        if (SalesOrder(type) || access.Subscriber.Billing != ConnectionRequests.Manual) return null;
        var term = await ManualBilling.Current(db, access.Subscriber.Id, ct);
        return term?.InvoiceRate is not null ? term : null;
    }

    public static string Confirmation(PreparedDocument prepared, ManualBillingTerm? term) =>
        term is null ? prepared.Confirmation : Digest(new { prepared.Confirmation, TermId = term.Id });

    public async Task<FiscalDocument?> Commit(Guid subscriber, Guid companyId, string type, CommitInput request, HttpContext http, CancellationToken ct)
    {
        var key = Key(request.Key);
        Need(request.Document is not null, "document", "Supply the document inputs.");
        var input = request.Document!;
        Need(input.Action == Action(type), "action", "Use the final action for this document type.");
        var actor = http.UserId();
        var digest = Digest(new { type, input });
        await using var tx = await db.LockSubscriberAsync(subscriber, ct);
        var scope = await DocumentEndpoints.Access(subscriber, companyId, Permission(type, true), http, db, ct);
        if (scope is null || !DocumentEndpoints.MayUseSource(input, scope.Grant)) return null;
        var prior = await Prior(subscriber, companyId, actor, key, ct);
        if (prior is not null)
        {
            if (prior.Digest != digest) throw new CommitmentConflict("This operation key already identifies a different document request.");
            return await relationships.Scope(subscriber, companyId).AsNoTracking().SingleAsync(x => x.Id == prior.DocumentId, ct);
        }

        if (scope.Company.ArchivedAt is not null)
            throw new CommitmentConflict("Restore the company before posting a new document.");
        if (!await CanCommit(type, scope, input.BranchId, input.Date, ct))
            throw new CommitmentConflict("Save & Send requires current issuance approval for this document type and branch.");
        Need(scope.Company.ConfigurationStatus == ConfigurationStatus.Configured, "company", "Complete company configuration before committing a document.");
        var now = DateTimeOffset.UtcNow;
        if (!await credits.AllowsOperations(subscriber, now, ct))
            throw new CommitmentConflict("The subscription does not allow new document commitment.");
        var prepared = await assembly.Prepare(scope.Company, actor, type, input, LocalFixture(scope.Grant), ct,
            scope.Grant.Grants.Contains("DiscountGroups.Manage"), committing: true);
        var term = await MeteredTerms(scope.Grant, type, ct);
        if (!SalesOrder(type) || request.Confirmation is not null)
            if (request.Confirmation != Confirmation(prepared, term))
                throw new CommitmentConflict("The current calculation, company settings or billing terms changed. Preview again before committing.");

        var doc = prepared.Document;
        if (!SalesOrder(type))
        {
            var delivery = Read<DeliveryStamp>(doc.Snapshot.Delivery);
            Need(await SenderReady(doc, delivery, ct), "sender", "Set up the company sender and verify its SMTP settings when required.");
            Need(LocalFixture(scope.Grant) ? CanDeliverLocally(delivery.Recipient) : TemplateRules.Mailbox(delivery.Recipient),
                "recipient", "Choose an authorized customer email.");
            if (!doc.DevelopmentFixture && type == "CreditMemo")
                Need(await relationships.Scope(subscriber, companyId).AnyAsync(x =>
                    x.Id == doc.SourceDocumentId && x.Type == "SalesInvoice" && !x.DevelopmentFixture, ct),
                    "sourceDocumentId", "Choose a production Sales Invoice.");
        }
        var series = prepared.Series ?? throw new CommitmentConflict("Publish an effective numbering series for this company or branch.");
        if (prepared.PermitBlock is not null) throw new CommitmentConflict(prepared.PermitBlock);
        var sequence = await settings.NextSequence(series, ct);
        if (sequence > DocumentSettings.Maximum(series.Digits))
            throw new CommitmentConflict("This numbering series is exhausted.");
        CreditReservation? reservation = null;
        if (term is not null)
        {
            doc.ManualBillingTermId = term.Id;
            doc.Credits = 0;
        }
        else
            reservation = await credits.Reserve(subscriber, companyId, actor, doc.Id, type, Action(type),
                "document-" + Digest(new { companyId, actor, key }), now, ct);
        doc.Number = series.Prefix + sequence.ToString("D" + series.Digits, CultureInfo.InvariantCulture);
        doc.SeriesId = series.Id;
        doc.CommittedAt = now;
        series.NextNumber = sequence + 1;
        doc.Snapshot.Numbering = Freeze(new { series.Id, series.Revision, series.Prefix, series.Digits, series.EffectiveFrom, series.BranchId, sequence });
        doc.Processing = new DocumentProcessing { SubscriberId = subscriber, CompanyId = companyId, DocumentId = doc.Id,
            Rendering = SalesOrder(type) ? "NotApplicable" : "Queued", ElectronicDelivery = SalesOrder(type) ? "NotApplicable" : "PendingPdf",
            Accounting = "AwaitingConnection", Regulator = SalesOrder(type) ? "NotApplicable" : "AuthorizationRequired" };
        db.FiscalDocuments.Add(doc);
        db.DocumentAllocations.AddRange(prepared.Allocations);
        db.DocumentCommitments.Add(new DocumentCommitment { SubscriberId = subscriber, CompanyId = companyId, ActorId = actor,
            Key = key, Digest = digest, DocumentId = doc.Id });
        var accounting = Job(doc, "Accounting", "initial", now, state: "AwaitingConnection");
        db.DocumentOutboxMessages.Add(accounting);
        await routing.Pin(doc, accounting, doc.Processing, true, ct);
        if (!SalesOrder(type))
        {
            if (PlatformManagedIssuance(scope.Grant))
                db.Audit("Documents.PlatformManagedIssuance", actor, subscriber, doc.Id, companyId);
            await CanonicalInvoices.Capture(db, doc, ct);
            db.DocumentOutboxMessages.Add(Job(doc, "Render", "initial", now));
        }
        if (reservation is not null)
            await credits.Complete(reservation, true, now, ct);
        if (input.Cwt is not null || input.CreditableVatWithholding || input.Lines!.Any(line => line.WhtRate.HasValue))
            db.Audit("Documents.CreditableWithholdingRecorded", actor, subscriber, doc.Id);
        db.Audit("Documents." + type + ".Committed", actor, subscriber, doc.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return doc;
    }

    public Task<DocumentCommitment?> Prior(Guid subscriber, Guid company, Guid actor, string key, CancellationToken ct) =>
        db.DocumentCommitments.AsNoTracking().SingleOrDefaultAsync(x => x.SubscriberId == subscriber && x.CompanyId == company && x.ActorId == actor && x.Key == key, ct);

    public static DocumentOutboxMessage Job(FiscalDocument doc, string kind, string operation, DateTimeOffset now, string? recipient = null, string state = "Pending") =>
        new() { SubscriberId = doc.SubscriberId, CompanyId = doc.CompanyId, DocumentId = doc.Id, Kind = kind, Operation = operation,
            State = state, AvailableAt = now, CreatedAt = now, Recipient = recipient };
}

