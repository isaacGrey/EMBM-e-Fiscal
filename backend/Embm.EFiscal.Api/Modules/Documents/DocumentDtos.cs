using Embm.EFiscal.Api.Modules.Billing;
using Embm.EFiscal.Api.Modules.CompanyConfiguration;
using static Embm.EFiscal.Api.Modules.Documents.DocumentRules;

namespace Embm.EFiscal.Api.Modules.Documents;

internal static class DocumentDtos
{
    public static object Receipt(FiscalDocument doc) => new
    {
        doc.Id, doc.Type, doc.Number, doc.Date, doc.Currency, doc.CustomerId, doc.CustomerCode, doc.CustomerName,
        doc.BranchId, doc.Credits, doc.CommittedAt, doc.DevelopmentFixture, doc.SourceDocumentId, doc.ExternalOrderNumber,
        total = Money(doc.Total), amountDue = Money(doc.AmountDue), payAsYouGo = doc.ManualBillingTermId.HasValue
    };

    public static object Totals(FiscalDocument doc) => new
    {
        grossSales = Money(doc.GrossSales), commercialDiscount = Money(doc.CommercialDiscount), statutoryDiscount = Money(doc.StatutoryDiscount),
        vatableSales = Money(doc.VatableSales), vatExemptSales = Money(doc.ExemptSales), zeroRatedSales = Money(doc.ZeroRatedSales),
        nonVatSales = Money(doc.NonVatSales), vat = Money(doc.Vat), incomeWithholding = Money(doc.IncomeWithholding),
        vatWithholding = Money(doc.VatWithholding), netSales = Money(doc.Total - doc.Vat), total = Money(doc.Total), amountDue = Money(doc.AmountDue), rounding = Money(doc.Rounding)
    };

    internal static object Presentation(FiscalDocument doc)
    {
        var sales = DocumentSalesPresentation.From(doc);
        return new { grossSalesIncludingVat = Money(sales.GrossSalesIncludingVat),
            salesAfterCommercialDiscount = Money(sales.SalesAfterCommercialDiscount),
            salesBeforeStatutoryDiscountExcludingVat = Money(sales.SalesBeforeStatutoryDiscountExcludingVat) };
    }

    public static object Line(FiscalDocumentLine line) => new
    {
        line.Id, line.Position, line.ItemId, line.ItemCode, line.Description, line.UnitId, line.UnitCode,
        quantity = Money(line.Quantity), unitPrice = Money(line.UnitPrice), baseFactor = Money(line.BaseFactor),
        gross = Money(line.Gross), vat = Money(line.Vat), commercialDiscount = Money(line.CommercialDiscount),
        statutoryDiscount = Money(line.StatutoryDiscount), vatableSales = Money(line.VatableSales), vatExemptSales = Money(line.ExemptSales),
        zeroRatedSales = Money(line.ZeroRatedSales), nonVatSales = Money(line.NonVatSales), incomeWithholding = Money(line.IncomeWithholding),
        vatWithholding = Money(line.VatWithholding), netSales = Money(line.Total - line.Vat), total = Money(line.Total), line.Terms
    };

    public static async Task<object> Preview(PreparedDocument prepared, DocumentInput input, long? balance, ManualBillingTerm? billing, DocumentCommitService service,
        bool issuanceAllowed, CancellationToken ct)
    {
        var doc = prepared.Document;
        var template = Read<DocumentTemplates>(doc.Snapshot.Templates);
        var delivery = Read<DeliveryStamp>(doc.Snapshot.Delivery);
        var header = Read<DocumentHeader>(doc.Snapshot.Header);
        return new
        {
            confirmation = DocumentCommitService.Confirmation(prepared, billing),
            doc.Type, doc.Date, doc.DueDate, doc.Currency, doc.Precision, exchangeRate = Money(doc.ExchangeRate),
            doc.CustomerId, doc.CustomerCode, doc.CustomerName, doc.SourceDocumentId, doc.ExternalOrderNumber,
            documentNumber = (string?)null, seriesConfigured = prepared.Series is not null, prepared.PermitBlock, issuanceAllowed, header.SalePayment,
            totals = Totals(doc), salesPresentation = Presentation(doc),
            coveredCwtSales = doc.Type == "SalesInvoice" && doc.Currency == "PHP"
                ? Money(InvoiceFiscalDetails.CoveredSales(doc, input.Lines!).Sum()) : null,
            parties = doc.Snapshot.Parties, lines = doc.Lines.Select(Line), recipients = prepared.Recipients, delivery.Recipient,
            senderConfigured = await service.SenderReady(doc, delivery, ct),
            senderProvider = delivery.Sender?.Provider,
            recipientReady = doc.DevelopmentFixture ? service.CanDeliverLocally(delivery.Recipient) : TemplateRules.Mailbox(delivery.Recipient),
            pdfTemplate = template.Pdf is null ? null : new { template.Pdf.Id, template.Pdf.Name, template.Pdf.Version },
            emailTemplate = template.Email is null ? null : new { template.Email.Id, template.Email.Name, template.Email.Version },
            availableCredits = balance, credits = billing is null ? doc.Credits : 0,
            remainingCredits = balance is null ? (long?)null : Math.Max(0, balance.Value - doc.Credits),
            billingChargePhp = billing is null ? null : doc.Type == "SalesInvoice" ? billing.InvoiceRate : 0m
        };
    }
}

internal readonly record struct DocumentSalesPresentation(decimal GrossSalesIncludingVat, decimal SalesAfterCommercialDiscount,
    decimal SalesBeforeStatutoryDiscountExcludingVat)
{
    internal static DocumentSalesPresentation From(FiscalDocument doc) => new(
        doc.Total + doc.CommercialDiscount + doc.StatutoryDiscount,
        doc.Total + doc.StatutoryDiscount,
        doc.Total + doc.StatutoryDiscount - doc.Vat);
}

