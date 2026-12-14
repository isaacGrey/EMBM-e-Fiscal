using System.Text.Json;
using System.Text.Json.Nodes;
using Embm.EFiscal.AccountingSuite;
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
        accountingSuite.MapPut("/mappings", ConfigureSuiteMapping).AddEndpointFilter(Access(Mapping, true));
        accountingSuite.MapGet("/mappings", ViewSuiteMapping).AddEndpointFilter(Access(Mapping));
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
                new { documentType = "CreditMemo", action = DocumentRules.Action("CreditMemo"), accounting = "SandboxServiceReturnVerified", fiscalEvidence = "InternalStructuredInvoice" },
                new { documentType = "SalesOrder", action = DocumentRules.Action("SalesOrder"), accounting = "SandboxPostingVerified", fiscalEvidence = "NotApplicable" }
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
            transferAvailable = await db.SyncOperations.AnyAsync(x => x.Id == operation && x.SubscriberId == subscriber &&
                x.CompanyId == company && db.DesktopAgentRegistrations.Any(bridge => bridge.Id == x.BridgeRegistrationId &&
                    bridge.SubscriberId == subscriber && bridge.CompanyId == company && bridge.RevokedAt == null), ct),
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

    internal static JsonElement? ProviderPayload(FiscalDocument invoice, SuiteInvoiceMapping mapping, SuiteSource? sourceLink = null)
    {
        if (invoice.CustomerId != mapping.CustomerId || invoice.BranchId != mapping.BranchId ||
            (invoice.SourceDocumentId.HasValue && sourceLink is null) || invoice.ExternalOrderKey is not null || invoice.Lines.Count > 24 ||
            invoice.Lines.Any(x => x.ItemId != mapping.ItemId || x.UnitId != mapping.UnitId) ||
            DraftValues(invoice, invoice.Type) is not { } draft)
            return null;
        var source = JsonSerializer.SerializeToNode(draft, BridgeProtocol.Json)!.AsObject();
        var header = source["header"]!.DeepClone().AsObject();
        var refs = mapping.References;
        var terms = DocumentRules.Read<DocumentHeader>(invoice.Snapshot.Header);
        if (terms.Class?.Id != mapping.ClassId || refs.HasClass &&
            (terms.Class is null || refs.HeaderClass is null || refs.LineClass is null))
            return null;
        var headerClass = terms.Class is not null ? refs.HeaderClass : null;
        var lineClass = terms.Class is not null ? refs.LineClass : null;
        var credit = invoice.Type == "CreditMemo";
        if (credit && (sourceLink is null || sourceLink.HeaderClass != headerClass || sourceLink.LineClass != lineClass ||
            terms.AdjustmentKind != "Return"))
            return null;
        header["Date"] = invoice.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "T00:00:00";
        header["Company_Key"] = refs.Customer;
        header["BillTo_Key"] = refs.BillTo;
        header["ShipTo_Key"] = refs.ShipTo;
        header["Currency_Key"] = refs.Currency;
        header["Terms_Key"] = refs.Terms;
        header["Location_Key"] = refs.Location;
        if (headerClass is Guid providerHeaderClass) header["Class_Key"] = providerHeaderClass;
        if (invoice.Type == "SalesOrder")
        {
            header.Remove("DueDate");
            var requested = DocumentRules.Read<DocumentHeader>(invoice.Snapshot.Header).RequestedDeliveryDate ?? invoice.Date;
            header["DeliveryDate"] = requested.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "T00:00:00";
        }
        else
        {
            header["DueDate"] = invoice.DueDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "T00:00:00";
            header["ARAccount_Key"] = refs.ArAccount;
        }
        if (credit)
        {
            header.Remove("RefNum");
            header.Remove("Terms_Key");
            header.Remove("BillTo_Key");
            header.Remove("ShipTo_Key");
            header["ShipFrom_Key"] = refs.ShipTo;
            header["ReturnType"] = "CreditMemo";
            header["ParentDocument"] = sourceLink!.Id.ToString();
            header["ParentDocument_Type"] = "StandardODATA.Document_SalesInvoice";
        }
        var lines = new JsonArray();
        var taxes = new JsonArray();
        foreach (var row in source["lines"]!.AsArray())
        {
            var line = row!["values"]!.DeepClone().AsObject();
            line["LineNumber"] = (lines.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            line["Product_Key"] = refs.Product;
            line["UnitSet_Key"] = refs.UnitSet;
            line["Unit_Key"] = refs.Unit;
            line["Location_Key"] = refs.Location;
            if (lineClass is Guid providerLineClass) line["Class_Key"] = providerLineClass;
            if (sourceLink is not null)
            {
                if (!Guid.TryParse(line["LineID"]!.GetValue<string>(), out var lineId) ||
                    !sourceLink.Lines.TryGetValue(lineId, out var original)) return null;
                line[credit ? "Invoice_Key" : "Order_Key"] = sourceLink.Id;
                line[credit ? "InvoiceLineID" : "OrderLineID"] = original.ToString();
                if (credit && sourceLink.OrderLines is { } orderLines)
                {
                    if (!orderLines.TryGetValue(original, out var orderLine)) return null;
                    line["Order_Key"] = orderLine.Order;
                    line["OrderLineID"] = orderLine.Line;
                }
            }
            lines.Add(line);
            taxes.Add(new JsonObject
            {
                ["LineNumber"] = (taxes.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["ParentLineID"] = line["LineID"]!.DeepClone(), ["Tax_Key"] = refs.Tax, ["Rate_Key"] = refs.TaxRate,
                ["Amount"] = line["VAT"]!.DeepClone(), ["BaseAmount"] = row["taxBase"]!.DeepClone(),
                ["BaseQuantity"] = line["QtyUnits"]!.DeepClone()
            });
        }
        header["LineItems"] = lines;
        header["Taxes"] = taxes;
        return JsonSerializer.SerializeToElement(header, BridgeProtocol.Json);
    }

    internal static object? Draft(FiscalDocument invoice) => DraftValues(invoice, "SalesInvoice");

    private static object? DraftValues(FiscalDocument invoice, string type)
    {
        if (invoice.Type != type || BridgeProtocol.Entity(type) is null || invoice.Lines.Count == 0 || invoice.Currency != "PHP" ||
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
            var terms = SpecImport.Get(line.Terms, "originalTerms") ?? line.Terms;
            if (FieldMapper.CommittedLineDiscountRate(line, terms, invoice.Precision) is not decimal discountRate ||
                !Supports(line, terms, net)) return null;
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

    private static bool Supports(FiscalDocumentLine line, JsonElement terms, decimal net) =>
        SpecImport.Str(terms, "classification") == "VATable" && SpecImport.Get(terms, "inclusive") is { ValueKind: JsonValueKind.False } &&
        line.Quantity > 0 && line.UnitPrice >= 0 && line.BaseFactor == 1 && line.Gross == line.Quantity * line.UnitPrice &&
        net > 0 && line.VatableSales == net && line.ExemptSales == 0 && line.ZeroRatedSales == 0 && line.NonVatSales == 0 &&
        line.StatutoryDiscount == 0 && line.IncomeWithholding == 0 && line.VatWithholding == 0 &&
        FinancialMath.Round(net * 0.12m, 2) == line.Vat && line.Total == net + line.Vat;
}

internal sealed record SuiteSource(Guid Id, IReadOnlyDictionary<Guid, Guid> Lines, Guid? HeaderClass = null, Guid? LineClass = null,
    IReadOnlyDictionary<Guid, SuiteOrderLine>? OrderLines = null);
internal sealed record SuiteOrderLine(Guid Order, Guid Line);
