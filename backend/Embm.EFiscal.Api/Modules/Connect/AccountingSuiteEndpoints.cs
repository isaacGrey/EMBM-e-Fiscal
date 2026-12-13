using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Connect;

internal static partial class ClientConnectEndpoints
{
    private static void MapAccountingSuite(RouteGroupBuilder group)
    {
        var accountingSuite = group.MapGroup("/accountingsuite").AddEndpointFilter((context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "private, no-store";
            return next(context);
        });
        accountingSuite.MapGet("/contract", AccountingSuiteContract).AddEndpointFilter(Access(Mapping));
        accountingSuite.MapGet("/sales-invoices/{id:guid}/preview", PreviewAccountingSuiteInvoice).AddEndpointFilter(Access(Mapping));
        accountingSuite.MapGet("/documents/{type}/{id:guid}/handoff", AccountingSuiteHandoff).AddEndpointFilter(Access(Manage));
    }

    private static IResult AccountingSuiteContract() => Results.Ok(new
        {
            version = AccountingSuiteInvoice.Version,
            handoffVersion = "accountingsuite-outbound-v1",
            sourceSystem = "EMBM eFiscal",
            transport = "WindowsBridgeRequired",
            destinationEditLock = "NotRequired",
            modules = new[]
            {
                new { documentType = "SalesInvoice", action = DocumentRules.Action("SalesInvoice"), accounting = "SandboxPostingVerified", fiscalEvidence = "InternalStructuredInvoice" },
                new { documentType = "CreditMemo", action = DocumentRules.Action("CreditMemo"), accounting = "ProviderMappingRequired", fiscalEvidence = "InternalStructuredInvoice" },
                new { documentType = "SalesOrder", action = DocumentRules.Action("SalesOrder"), accounting = "ProviderMappingRequired", fiscalEvidence = "NotApplicable" }
            },
            posting = "SandboxPostingVerified",
            regulatoryValidation = "NotPerformed"
        });

    private static async Task<IResult> PreviewAccountingSuiteInvoice(Guid subscriber, Guid company, Guid id, HttpContext http,
        EfiscalDbContext db, CancellationToken ct)
    {
        const string type = "SalesInvoice";
        if (await DocumentEndpoints.Access(subscriber, company, DocumentRules.Permission(type, false), http, db, ct) is null)
            return TenantAccess.Missing();
        var invoice = await AccountingSuiteDocuments(db, http, subscriber, company, type).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (invoice is null) return TenantAccess.Missing();

        var draft = AccountingSuiteInvoice.Draft(invoice);
        return Results.Ok(new
        {
            version = AccountingSuiteInvoice.Version,
            invoice.Id, invoice.Number,
            status = draft is null ? "MappingReviewRequired" : "DraftPreview",
            posting = "SandboxPostingVerified",
            providerValues = draft,
            fiscalTotals = DocumentDtos.Totals(invoice),
            fiscalEvidencePath = $"/api/workspace/{subscriber}/companies/{company}/documents/{type}/{id}/structured"
        });
    }

    private static async Task<IResult> AccountingSuiteHandoff(Guid subscriber, Guid company, string type, Guid id,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (!DocumentRules.Types.Contains(type) ||
            await DocumentEndpoints.Access(subscriber, company, DocumentRules.Permission(type, false), http, db, ct) is null)
            return TenantAccess.Missing();

        var document = await AccountingSuiteDocuments(db, http, subscriber, company, type).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (document is null) return TenantAccess.Missing();

        var operation = await db.DocumentOutboxMessages.AsNoTracking().Where(x => x.SubscriberId == subscriber &&
            x.CompanyId == company && x.DocumentId == id && x.Kind == "Accounting" && x.Operation == "initial")
            .Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct);
        if (operation is null) return TenantAccess.Missing();

        var lineIds = document.Lines.Select(line => line.Id).ToArray();
        var sourceLines = await db.DocumentAllocations.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company && lineIds.Contains(x.LineId))
            .OrderBy(x => x.LineId).Select(x => new { x.LineId, x.SourceLineId, x.ExternalLineKey, x.Kind,
                x.Quantity, x.Amount }).ToArrayAsync(ct);
        var header = DocumentRules.Read<DocumentHeader>(document.Snapshot.Header);
        var fields = FieldMapper.Document(document, document.SourceDocumentId?.ToString("N"));
        fields.Header.Remove("customHeader");
        foreach (var line in fields.Lines) line.Remove("customLine");

        return Results.Ok(new
        {
            version = "accountingsuite-outbound-v1",
            sourceSystem = "EMBM eFiscal",
            sourceReference = id.ToString("N"),
            accountingOperationId = operation.Value,
            document.Type, document.Number, document.BranchId, document.CommittedAt,
            action = DocumentRules.Action(type),
            sourceReadOnly = true,
            destinationEditLock = "NotRequired",
            transferAvailable = false,
            financialDirection = type == "CreditMemo" ? "Reversal" : "Original",
            relationship = new { document.SourceDocumentId, document.HistoricalInvoiceReferenceId, document.ExternalOrderKey,
                header.SourceNumber, header.AdjustmentKind, header.AdjustmentReason, sourceLines },
            dates = new { document.Date, document.DueDate, header.RequestedDeliveryDate },
            header.PurchaseOrderReference, header.ExternalReference, header.WarehouseReference,
            lineReferences = document.Lines.OrderBy(line => line.Position).Select(line => new { line.Position, line.Id }),
            fields,
            fiscalEvidencePath = DocumentRules.SalesOrder(type) ? null : $"/api/workspace/{subscriber}/companies/{company}/documents/{type}/{id}/structured"
        });
    }

    private static IQueryable<FiscalDocument> AccountingSuiteDocuments(EfiscalDbContext db, HttpContext http,
        Guid subscriber, Guid company, string type)
    {
        var developmentFixture = Grant(http).Subscriber.DevelopmentFixture;
        return db.FiscalDocuments.AsNoTracking().Include(x => x.Snapshot).Include(x => x.Lines).Where(x =>
            x.SubscriberId == subscriber && x.CompanyId == company && x.Type == type && x.DevelopmentFixture == developmentFixture);
    }
}

internal static class AccountingSuiteInvoice
{
    internal const string Version = "accountingsuite-sales-invoice-v2";

    internal static object? Draft(FiscalDocument invoice)
    {
        if (invoice.Type != "SalesInvoice" || invoice.Lines.Count == 0 || invoice.Currency != "PHP" ||
            invoice.Precision != 2 || invoice.ExchangeRate != 1 || invoice.Rounding != 0 || invoice.StatutoryDiscount != 0 ||
            invoice.IncomeWithholding != 0 || invoice.VatWithholding != 0 || invoice.AmountDue != invoice.Total ||
            invoice.Total != invoice.VatableSales + invoice.Vat)
            return null;

        var mapping = FieldMapper.Document(invoice);
        var lines = invoice.Lines.OrderBy(line => line.Position).ToArray();
        var output = new List<object>();
        for (var position = 0; position < lines.Length; position++)
        {
            var line = lines[position];
            var net = line.Gross - line.CommercialDiscount;
            if (mapping.Lines[position]["discountRate"] is not decimal discountRate || !Supports(line, net)) return null;
            output.Add(new
            {
                references = new { product = line.ItemId, unit = line.UnitId, taxGroup = mapping.Lines[position].GetValueOrDefault("taxCode") },
                values = new Dictionary<string, object>
                {
                    ["LineNumber"] = line.Position, ["LineID"] = line.Id.ToString(), ["ProductDescription"] = line.Description,
                    ["QtyUnits"] = line.Quantity, ["QtyUM"] = line.Quantity, ["PriceUnits"] = line.UnitPrice, ["Subtotal"] = line.Gross,
                    ["DiscountType"] = discountRate > 0 ? "Percent" : "", ["DiscountPercent"] = discountRate,
                    ["Discount"] = line.CommercialDiscount, ["LineTotal"] = net, ["VAT"] = line.Vat,
                    ["TaxesTotal"] = line.Vat, ["LineTotalWithTaxes"] = line.Total
                },
                taxBase = net
            });
        }

        var sourceReference = invoice.Id.ToString("N");
        return new
        {
            entity = "Document_SalesInvoice",
            references = new { customer = invoice.CustomerId, branch = invoice.BranchId, currency = invoice.Currency,
                paymentTerm = mapping.Header.GetValueOrDefault("paymentTerm") },
            header = new Dictionary<string, object>
            {
                ["RefNum"] = sourceReference[..20], ["Memo"] = $"EMBM eFiscal:{sourceReference}",
                ["Date"] = invoice.Date, ["DueDate"] = invoice.DueDate,
                ["PriceIncludesVAT"] = false, ["TaxBaseWithoutDiscount"] = false, ["ExchangeRate"] = invoice.ExchangeRate,
                ["DiscountLineItems"] = invoice.CommercialDiscount > 0, ["LineSubtotal"] = invoice.GrossSales,
                ["Subtotal"] = invoice.VatableSales, ["VATTotal"] = invoice.Vat, ["TaxesTotal"] = invoice.Vat, ["DocumentTotal"] = invoice.Total
            },
            lines = output
        };
    }

    private static bool Supports(FiscalDocumentLine line, decimal net) =>
        SpecImport.Str(line.Terms, "classification") == "VATable" && SpecImport.Get(line.Terms, "inclusive") is { ValueKind: JsonValueKind.False } &&
        line.Quantity > 0 && line.UnitPrice >= 0 && line.BaseFactor == 1 && line.Gross == line.Quantity * line.UnitPrice &&
        net > 0 && line.VatableSales == net && line.ExemptSales == 0 && line.ZeroRatedSales == 0 && line.NonVatSales == 0 &&
        line.StatutoryDiscount == 0 && line.IncomeWithholding == 0 && line.VatWithholding == 0 &&
        FinancialMath.Round(net * 0.12m, 2) == line.Vat && line.Total == net + line.Vat;
}
