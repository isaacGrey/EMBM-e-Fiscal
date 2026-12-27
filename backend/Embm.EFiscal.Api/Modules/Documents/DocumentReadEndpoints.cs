using System.Linq.Expressions;
using Embm.EFiscal.Api.Modules.Connect;
using Embm.EFiscal.Api.Modules.Reconciliation;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.Documents.DocumentRules;

namespace Embm.EFiscal.Api.Modules.Documents;

internal static partial class DocumentEndpoints
{
    private static async Task<IResult> Register(Guid subscriber, Guid company, string type, string? q, string? number,
        Guid? customer, Guid? branch, DateOnly? from, DateOnly? through, string? source, bool? charged, string? delivery,
        string? accounting, string? regulator, int? page, bool? export, string? format, string? sort, string? direction, HttpContext http, EfiscalDbContext db,
        DocumentRelationships documents, CancellationToken ct)
    {
        if (!Types.Contains(type) || await Access(subscriber, company, Permission(type, false), http, db, ct, existingRecords: true) is not { } scope
            || export == true && !scope.Grant.Grants.Contains(ExportPermission)) return TenantAccess.Missing();
        if (new[] { q, number, source, delivery, accounting, regulator }.Any(x => !ApiSupport.Optional(x, 120)) || from > through)
            return ApiSupport.Invalid("filter", "Choose supported filter values and a valid date range.");
        if (format is not (null or "csv" or "xlsx")) return ApiSupport.Invalid("format", "Choose CSV or Excel.");
        if (direction is not (null or "asc" or "desc")) return ApiSupport.Invalid("direction", "Choose ascending or descending order.");
        var query = documents.Scope(subscriber, company).AsNoTracking().Where(x => x.Type == type);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = Pattern(q);
            query = query.Where(x => EF.Functions.ILike(x.Number, pattern, @"\") || EF.Functions.ILike(x.CustomerCode, pattern, @"\")
                || EF.Functions.ILike(x.CustomerName, pattern, @"\"));
        }
        if (!string.IsNullOrWhiteSpace(number)) query = query.Where(x => x.Number == number.Trim());
        if (customer.HasValue) query = query.Where(x => x.CustomerId == customer);
        if (branch.HasValue) query = query.Where(x => x.BranchId == branch);
        if (from.HasValue) query = query.Where(x => x.Date >= from);
        if (through.HasValue) query = query.Where(x => x.Date <= through);
        if (!string.IsNullOrWhiteSpace(source))
        {
            var reference = Pattern(source);
            query = query.Where(x => x.SourceDocument != null && EF.Functions.ILike(x.SourceDocument.Number, reference, @"\")
                || x.ExternalOrderNumber != null && EF.Functions.ILike(x.ExternalOrderNumber, reference, @"\"));
        }
        if (charged.HasValue) query = query.Where(x => (x.Credits != 0) == charged);
        if (!string.IsNullOrWhiteSpace(delivery)) query = query.Where(x => x.Processing.ElectronicDelivery == delivery);
        if (!string.IsNullOrWhiteSpace(accounting)) query = query.Where(x => x.Processing.Accounting == accounting);
        if (!string.IsNullOrWhiteSpace(regulator)) query = query.Where(x => x.Processing.Regulator == regulator);
        var records = query.Include(x => x.Processing).Include(x => x.SourceDocument);
        IOrderedQueryable<FiscalDocument> Order<TKey>(Expression<Func<FiscalDocument, TKey>> field) =>
            direction == "asc" ? records.OrderBy(field) : records.OrderByDescending(field);
        var ordered = sort switch
        {
            null or "date" => Order(x => x.Date),
            "number" => Order(x => x.Number),
            "customer" => Order(x => x.CustomerName),
            "total" => Order(x => x.Total),
            "source" => Order(x => (x.SourceDocument == null ? x.ExternalOrderNumber : x.SourceDocument.Number) ?? ""),
            "credits" => Order(x => x.Credits),
            "delivery" => Order(x => x.Processing.ElectronicDelivery),
            "accounting" => Order(x => x.Processing.Accounting),
            _ => null
        };
        if (ordered is null) return ApiSupport.Invalid("sort", "Choose a supported transaction column.");
        var sorted = ordered.ThenByDescending(x => x.CommittedAt).ThenBy(x => x.Id);
        var index = Math.Clamp(page ?? 1, 1, 100_000);
        var total = await query.CountAsync(ct);
        if (export == true && total > 1000) return ApiSupport.Invalid("export", "Filter to 1,000 documents or fewer.");
        var rows = await (export == true ? sorted.Take(1000) : sorted.Skip((index - 1) * 25).Take(25)).ToArrayAsync(ct);
        if (export != true) return Results.Ok(new { page = index, pageSize = 25, total,
            items = rows.Select(x => new { document = DocumentDtos.Receipt(x), sourceNumber = x.SourceDocument?.Number ?? x.ExternalOrderNumber,
                rendering = x.Processing.Rendering, electronicDelivery = x.Processing.ElectronicDelivery, accounting = x.Processing.Accounting,
                regulator = x.Processing.Regulator }) });
        List<string[]> output = [["Number", "Date", "Customer", "Currency", "Total", "Credits", "Source", "Electronic delivery", "Accounting", "Regulator",
            "Customer code", "Due date", "Gross sales", "Commercial discount", "Statutory discount", "VATable sales", "VAT-exempt sales",
            "Zero-rated sales", "Non-VAT sales", "VAT", "Income withholding", "VAT withholding", "Amount due", "PHP exchange rate"]];
        output.AddRange(rows.Select(x => new[] { x.Number, x.Date.ToString("yyyy-MM-dd"), x.CustomerName, x.Currency, Money(x.Total), x.Credits.ToString(),
            x.SourceDocument?.Number ?? x.ExternalOrderNumber ?? "", x.Processing.ElectronicDelivery, x.Processing.Accounting, x.Processing.Regulator,
            x.CustomerCode, x.DueDate.ToString("yyyy-MM-dd"), Money(x.GrossSales), Money(x.CommercialDiscount), Money(x.StatutoryDiscount),
            Money(x.VatableSales), Money(x.ExemptSales), Money(x.ZeroRatedSales), Money(x.NonVatSales), Money(x.Vat), Money(x.IncomeWithholding),
            Money(x.VatWithholding), Money(x.AmountDue), Money(x.ExchangeRate) }));
        var extension = format ?? "csv";
        var numericColumns = Enumerable.Range(12, 12).Append(4).Append(5).ToHashSet();
        return Results.File(MasterSpreadsheet.Write(output, extension, type, numericColumns),
            extension == "xlsx" ? MasterSpreadsheet.ExcelMediaType : "text/csv; charset=utf-8", type + "-register." + extension);
    }

    private sealed record SourceChoice(string Id, string Number, DateOnly Date, string? Reference, string Currency,
        string? Total, string? UsedAmount, string? RemainingAmount, string Status, string Kind, string? Provider = null);

    private static string? SourceReference(FiscalDocument doc)
    {
        var header = Read<DocumentHeader>(doc.Snapshot.Header);
        return header.PurchaseOrderReference ?? header.ExternalReference ?? header.SourceNumber ?? doc.ExternalOrderNumber;
    }

    private static async Task<IResult> CustomerSources(Guid subscriber, Guid company, string type, Guid customer, Guid? branch,
        DateOnly? on, string? q, string? adjustment, HttpContext http, EfiscalDbContext db, DocumentRelationships documents,
        DocumentCommitService service, ConnectedSalesOrders connected, HistoricalCreditSource historical, CancellationToken ct)
    {
        if (type is not ("SalesInvoice" or "CreditMemo") ||
            await Access(subscriber, company, Permission(type, true), http, db, ct) is not { } access)
            return TenantAccess.Missing();
        var invoice = type == "SalesInvoice";
        var sourceType = invoice ? "SalesOrder" : "SalesInvoice";
        if (!access.Grant.Grants.Contains(Permission(sourceType, false))) return TenantAccess.Missing();
        if (customer == Guid.Empty || branch == Guid.Empty || !ApiSupport.Optional(q, 120) || adjustment is not (null or "Return" or "PriceAdjustment"))
            return ApiSupport.Invalid("source", "Choose a customer, branch and supported source filters.");
        if (branch.HasValue && !await db.Branches.AnyAsync(x => x.SubscriberId == subscriber && x.CompanyId == company && x.Id == branch, ct))
            return TenantAccess.Missing();
        var search = string.IsNullOrWhiteSpace(q) ? null : q.Trim();
        var source = documents.Scope(subscriber, company).AsNoTracking()
            .Where(x => x.Type == sourceType && x.CustomerId == customer && (!on.HasValue || x.Date <= on) &&
                (!branch.HasValue || x.BranchId == branch));
        if (search is not null)
        {
            var pattern = Pattern(search);
            source = source.Where(x => EF.Functions.ILike(x.Number, pattern, @"\") ||
                EF.Functions.ILike(x.Snapshot.Header.GetProperty("purchaseOrderReference").GetString()!, pattern, @"\") ||
                EF.Functions.ILike(x.Snapshot.Header.GetProperty("externalReference").GetString()!, pattern, @"\") ||
                EF.Functions.ILike(x.Snapshot.Header.GetProperty("sourceNumber").GetString()!, pattern, @"\"));
        }
        var allocations = db.DocumentAllocations.Where(x => x.SubscriberId == subscriber && x.CompanyId == company);
        if (invoice)
            source = source.Where(x => x.Lines.Any(line => line.Quantity * line.BaseFactor >
                allocations.Where(a => a.SourceLineId == line.Id).Sum(a => a.Quantity)));
        else
            source = source.Where(x => x.Lines.Any(line => line.StatutoryDiscount == 0 &&
                line.Total > allocations.Where(a => a.SourceLineId == line.Id).Sum(a => a.Amount) &&
                (adjustment == "PriceAdjustment" || line.Quantity > allocations.Where(a => a.SourceLineId == line.Id).Sum(a => a.Quantity))));
        var records = await source.OrderByDescending(x => x.Date).ThenByDescending(x => x.CommittedAt).ThenBy(x => x.Id)
            .Take(50).Include(x => x.Snapshot).Include(x => x.Lines).AsSplitQuery().ToArrayAsync(ct);
        var applied = await documents.Allocated(subscriber, company, records.SelectMany(x => x.Lines).Select(x => x.Id).ToArray(), ct);
        var items = records.Select(doc =>
        {
            var used = doc.Lines.Sum(line => applied.GetValueOrDefault(line.Id).Amount);
            var changed = doc.Lines.Any(line => applied.ContainsKey(line.Id));
            var remaining = invoice ? doc.Lines.Sum(line => FinancialMath.Round(
                    line.Total * Math.Max(0, 1m - applied.GetValueOrDefault(line.Id).Quantity / (line.Quantity * line.BaseFactor)), doc.Precision))
                : doc.Lines.Where(line => line.StatutoryDiscount == 0 &&
                    (adjustment == "PriceAdjustment" || line.Quantity > applied.GetValueOrDefault(line.Id).Quantity))
                    .Sum(line => Math.Max(0, line.Total - applied.GetValueOrDefault(line.Id).Amount));
            return new SourceChoice(doc.Id.ToString(), doc.Number, doc.Date, SourceReference(doc), doc.Currency,
                Money(doc.Total), invoice ? null : Money(used), Money(remaining),
                changed ? (invoice ? "Partially invoiced" : "Partially credited") : (invoice ? "Open" : "Posted"), "Native");
        }).ToList();

        if (invoice && service.LocalFixture(access.Grant) && access.Grant.Grants.Contains("Integration.Manage"))
        {
            foreach (var order in await connected.ForCustomer(subscriber, company, customer, branch, on, search, ct))
            {
                var used = await documents.AllocatedExternal(subscriber, company, order.Key, ct);
                if (!order.Lines.Any(line => line.Quantity * line.Factor > used.GetValueOrDefault(line.Key))) continue;
                var remainder = order.Lines.All(line => line.InvoiceableAmount.HasValue)
                    ? order.Lines.Sum(line => FinancialMath.Round(line.InvoiceableAmount!.Value *
                        Math.Max(0, 1m - used.GetValueOrDefault(line.Key) / (line.Quantity * line.Factor)), 2))
                    : (decimal?)null;
                items.Add(new(order.Key, order.Number, DateOnly.FromDateTime(order.SourceAt.UtcDateTime), order.RecordId, order.Currency,
                    order.Total.HasValue ? Money(order.Total.Value) : null, null, remainder.HasValue ? Money(remainder.Value) : null, order.Lines.Any(line => line.PreviouslyInvoiced > 0 || used.ContainsKey(line.Key))
                        ? "Partially invoiced" : order.Status ?? "Open", "ExternalOrder", order.Connector));
            }
        }
        else if (!invoice && service.LocalFixture(access.Grant) && access.Grant.Grants.Contains(Coverage.References))
        {
            var sourceDate = on;
            var candidates =
                from saved in db.AccountingReferences.AsNoTracking()
                join evidence in db.AccountingObservations.AsNoTracking() on
                    new { saved.SubscriberId, saved.CompanyId, Id = saved.ObservationId } equals
                    new { evidence.SubscriberId, evidence.CompanyId, evidence.Id }
                where saved.SubscriberId == subscriber && saved.CompanyId == company && evidence.Type == "SalesInvoice"
                    && (!sourceDate.HasValue || evidence.BusinessDate <= sourceDate)
                select new { saved.Id, evidence.Number, evidence.ExternalId, evidence.BusinessDate };
            if (search is not null)
            {
                var pattern = Pattern(search);
                candidates = candidates.Where(x => EF.Functions.ILike(x.Number, pattern, @"\") || EF.Functions.ILike(x.ExternalId, pattern, @"\"));
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var saved in await candidates.OrderByDescending(x => x.BusinessDate).ThenBy(x => x.Id).Take(50).ToArrayAsync(ct))
            {
                var original = await historical.Read(subscriber, company, saved.Id, ct);
                if (original is null || original.CustomerId != customer ||
                    (branch.HasValue && original.BranchId.HasValue && original.BranchId != branch) ||
                    !seen.Add(original.AllocationKey)) continue;
                var prior = await documents.HistoricalCredits(subscriber, company, original, ct);
                var credited = prior.Sum(x => x.Total);
                if (credited >= original.Line.Total || adjustment != "PriceAdjustment" && prior.Sum(x => x.Quantity) >= original.Line.Quantity)
                    continue;
                items.Add(new(saved.Id.ToString(), original.Number, original.Date, original.RecordId, "PHP",
                    Money(original.Line.Total), Money(credited), Money(original.Line.Total - credited),
                    credited > 0 ? "Partially credited" : "Posted", "ExternalInvoice", "Development accounting"));
            }
        }
        return Results.Ok(items.OrderByDescending(x => x.Date).ThenBy(x => x.Number).ThenBy(x => x.Id).Take(50));
    }

    private static async Task<IResult> Detail(Guid subscriber, Guid company, string type, Guid id, HttpContext http, EfiscalDbContext db,
        DocumentRelationships documents, CancellationToken ct)
    {
        if (!Types.Contains(type) || await Access(subscriber, company, Permission(type, false), http, db, ct, existingRecords: true) is not { } scope)
            return TenantAccess.Missing();
        var doc = await documents.Scope(subscriber, company).AsNoTracking().Include(x => x.Snapshot).Include(x => x.Processing)
            .Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == id && x.Type == type, ct);
        if (doc is null) return TenantAccess.Missing();
        var creditMemo = type == "SalesInvoice" ? await CreditMemoAvailability(doc, scope, documents, ct) : null;
        var salesInvoice = type == "SalesOrder" ? await SalesInvoiceAvailability(doc, scope, documents, ct) : null;
        var visibleTypes = Types.Where(kind => scope.Grant.Grants.Contains(Permission(kind, false))).ToArray();
        var related = await documents.Scope(subscriber, company).AsNoTracking().Where(x => visibleTypes.Contains(x.Type)
            && (x.Id == doc.SourceDocumentId || x.SourceDocumentId == doc.Id)).OrderByDescending(x => x.Date).Take(100).ToArrayAsync(ct);
        var file = await db.IssuedDocumentFiles.Where(x => x.SubscriberId == subscriber && x.CompanyId == company && x.DocumentId == id)
            .Select(x => new { x.Sha256, x.RenderedAt }).SingleOrDefaultAsync(ct);
        var accountingConfirmed = await db.ExternalDocumentIdentities.AsNoTracking().AnyAsync(
            x => x.SubscriberId == subscriber && x.CompanyId == company && x.DocumentId == id, ct);
        var delivery = await Attempts(db, subscriber, company, id).Take(100).ToArrayAsync(ct);
        var audit = await (from entry in db.SecurityAudits.AsNoTracking()
            where entry.SubscriberId == subscriber && entry.TargetId == id && (entry.CompanyId == null || entry.CompanyId == company)
            join user in db.Users.AsNoTracking() on entry.ActorId equals (Guid?)user.Id into actors
            from user in actors.DefaultIfEmpty()
            orderby entry.At descending, entry.Id descending
            select new { actorId = user != null && user.Kind == Modules.Identity.IdentityKind.Customer ? entry.ActorId : null,
                actor = user == null ? "System" : user.Kind == Modules.Identity.IdentityKind.Customer ? user.FullName : "Platform administrator",
                entry.Action, entry.At }).Take(100).ToArrayAsync(ct);
        var template = Read<DocumentTemplates>(doc.Snapshot.Templates);
        return Results.Ok(new { document = DocumentDtos.Receipt(doc), creditMemo, salesInvoice, totals = DocumentDtos.Totals(doc),
            salesPresentation = DocumentDtos.Presentation(doc), doc.DueDate, doc.Precision,
            exchangeRate = Money(doc.ExchangeRate), doc.Snapshot.Parties, header = HeaderWithoutSignature(doc.Snapshot.Header), doc.Snapshot.Numbering,
            templates = new { pdf = template.Pdf is null ? null : new { template.Pdf.Id, template.Pdf.Name, template.Pdf.Version },
                email = template.Email is null ? null : new { template.Email.Id, template.Email.Name, template.Email.Version } },
            lines = doc.Lines.OrderBy(x => x.Position).Select(DocumentDtos.Line), doc.Processing.Rendering, doc.Processing.ElectronicDelivery,
            doc.Processing.Accounting, accountingConfirmed, doc.Processing.Regulator, file, related = related.Select(DocumentDtos.Receipt), delivery, audit });
    }

    private sealed record CreditMemoActions(bool CanCreate, bool FullyCredited);

    private sealed record SalesInvoiceActions(bool CanCreate, bool FullyInvoiced);

    private static async Task<SalesInvoiceActions> SalesInvoiceAvailability(FiscalDocument order, DocumentAccess scope,
        DocumentRelationships documents, CancellationToken ct)
    {
        var applied = await documents.Allocated(order.SubscriberId, order.CompanyId, order.Lines.Select(line => line.Id).ToArray(), ct);
        var hasRemainingQuantity = order.Lines.Any(line => line.Quantity * line.BaseFactor > applied.GetValueOrDefault(line.Id).Quantity);
        var canCreate = hasRemainingQuantity && scope.Company.ArchivedAt is null &&
            scope.Grant.Subscriber.Status == CommercialStatus.Active && scope.Grant.Grants.Contains(Permission("SalesInvoice", true));
        return new(canCreate, order.Lines.Count > 0 && !hasRemainingQuantity);
    }

    private static async Task<CreditMemoActions> CreditMemoAvailability(FiscalDocument invoice, DocumentAccess scope,
        DocumentRelationships documents, CancellationToken ct)
    {
        var applied = await documents.Allocated(invoice.SubscriberId, invoice.CompanyId, invoice.Lines.Select(line => line.Id).ToArray(), ct);
        var fullyCredited = invoice.Total > 0 && invoice.Lines.All(line => line.Total <= applied.GetValueOrDefault(line.Id).Amount);
        // A price adjustment can still be available when the remaining return quantity is zero.
        var canCreate = scope.Company.ArchivedAt is null && scope.Grant.Subscriber.Status == CommercialStatus.Active &&
            scope.Grant.Grants.Contains(Permission("CreditMemo", true)) &&
            invoice.Lines.Any(line => line.StatutoryDiscount == 0 && line.Total > applied.GetValueOrDefault(line.Id).Amount);
        return new(canCreate, fullyCredited);
    }

    private static IQueryable<DocumentDeliveryAttempt> Attempts(EfiscalDbContext db, Guid subscriber, Guid company, Guid? document = null) =>
        db.DocumentDeliveryAttempts.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company
            && (document == null || x.DocumentId == document)).OrderByDescending(x => x.At).ThenByDescending(x => x.Id);

    private static string Pattern(string value) => "%" + value.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
}

