using System.Net;
using System.Text.Json;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using PdfSharp.Pdf.IO;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed partial class IdentityTenantTests
{
    [PostgresFact]
    public Task VatInvoiceFiscalPreviewPinsBuyerWithholdingSignatureAndCompanyPermit() =>
        InvoiceFiscalPreviewPinsBuyerWithholdingSignatureAndCompanyPermit("VAT", "SeniorCitizen", "12", "192", "188.4");

    [PostgresFact]
    public Task NonVatInvoiceFiscalPreviewPinsBuyerWithholdingSignatureAndCompanyPermit() =>
        InvoiceFiscalPreviewPinsBuyerWithholdingSignatureAndCompanyPermit("NonVAT", "PWD", "0", "180", "176.4");

    private async Task InvoiceFiscalPreviewPinsBuyerWithholdingSignatureAndCompanyPermit(
        string vatStatus, string category, string vat, string total, string due)
    {
        using var owner = await BillingBuyer();
        var f = await PaidCompany(owner, vatStatus == "VAT" ? "PERMIT-VAT" : "PERMIT-NONVAT");
        using var vendor = await ConnectorVendor(TenantEndpoints.OnboardClients);
        var today = ManilaToday();
        var permitPath = $"/api/vendor/onboarding/{f.Subscriber}/companies/{f.Company}/invoice-permit";
        var permit = new InvoicePermitInput(0, "QA-PTI-FIXTURE", today.AddDays(-1), today, today.AddDays(30),
            "SI-", 6, 20, 20, "QA-ATP-FIXTURE", today.AddDays(-1), "QA-ACCREDITATION", ConfigureNumbering: true);
        await Expect(Mutate(owner, permitPath, permit, HttpMethod.Put), HttpStatusCode.Forbidden);
        await Expect(Mutate(vendor, permitPath.Replace(f.Company.ToString(), Guid.NewGuid().ToString()), permit, HttpMethod.Put),
            HttpStatusCode.NotFound);
        await Expect(Mutate(vendor, permitPath, permit with { LastSerial = 1_000_000 }, HttpMethod.Put), HttpStatusCode.BadRequest);
        await Expect(Mutate(vendor, permitPath, permit, HttpMethod.Put), HttpStatusCode.OK);
        await Expect(Mutate(vendor, permitPath, permit, HttpMethod.Put), HttpStatusCode.Conflict);
        Assert.Equal("SI-000020", (await Json(vendor, permitPath)).GetProperty("nextInvoiceNumber").GetString());

        if (vatStatus == "NonVAT")
            await Expect(Mutate(owner, $"/api/workspace/{f.Subscriber}/companies/{f.Company}/taxpayer",
                new TaxpayerInput("000000000", vatStatus, "001", today.AddDays(-1), null, null), HttpMethod.Put), HttpStatusCode.NoContent);
        var master = MasterPath(f.Subscriber, f.Company);
        var tax = await Add(owner, master, "tax-groups", "QA-TAX", vatStatus == "VAT" ? Vat("Exclusive", "2026-01-01") : new
        {
            classification = "NonVAT", treatment = "Exclusive", rounding = "HalfAway", effectiveFrom = "2026-01-01",
            components = Array.Empty<object>(), authority = RegulatoryCatalog.NonVat, companyAuthorized = true
        });
        var item = await Add(owner, master, "items", "MEDICINE", new { itemType = "Goods", unit = f.Unit, price = "100", taxGroup = tax });
        var term = await Add(owner, master, "payment-terms", "NET15", new { method = "CalendarDays", days = "15" });
        var customer = await Add(owner, master, "customers", "ELIGIBLE", new
        {
            classification = "Individual", email = "eligible@example.test", paymentTerm = term
        });
        var discount = await Add(owner, master, "discount-groups", "MEDICINE", new
        {
            category, method = "Percentage", amount = "20", scope = "Line", priority = "10", combination = "Exclusive", taxTreatment = "VATExempt",
            authority = category == "PWD" ? RegulatoryCatalog.Pwd : RegulatoryCatalog.Senior, companyAuthorized = true, item, effectiveFrom = "2026-01-01"
        });
        const string type = "SalesInvoice";
        var basePath = f.Path + "/" + type;
        var payment = vatStatus == "VAT" ? "Cash" : "Charge";
        var input = Input(f, type) with
        {
            Date = today, CustomerId = customer, SalePayment = payment,
            Lines = [new(item, f.Unit, "2", null, tax, [discount], new(category, "1", true, true, true, true, false))],
            StatutoryIdentity = new(category, "QA-BUYER-ID", [[new(20, 70), new(320, 180), new(760, 100)]]),
            Cwt = new("buyer-confirmed", true, "QA123", "Synthetic buyer-confirmed payment", "2", "180", "QA-REFERENCE")
        };
        await Expect(Mutate(owner, basePath + "/preview", input with { StatutoryIdentity = null }), HttpStatusCode.BadRequest);
        await Expect(Mutate(owner, basePath + "/preview", input with { SalePayment = "Other" }), HttpStatusCode.BadRequest);
        await Expect(Mutate(owner, basePath + "/preview", input with { SalePayment = "Cash", PaymentTermId = term }), HttpStatusCode.BadRequest);
        await Expect(Mutate(owner, basePath + "/preview", input with { Cwt = input.Cwt! with { BuyerConfirmed = false } }), HttpStatusCode.BadRequest);
        await Expect(Mutate(owner, basePath + "/preview", input with { Cwt = input.Cwt! with { TaxBase = "181" } }), HttpStatusCode.BadRequest);
        var before = await Balance(owner, f.Subscriber);
        var preview = await DocPreview(owner, f, type, input);
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("permitBlock").ValueKind);
        Assert.Equal(payment, preview.GetProperty("salePayment").GetString());
        Assert.Equal(today.AddDays(payment == "Cash" ? 0 : 15).ToString("yyyy-MM-dd"), preview.GetProperty("dueDate").GetString());
        var amounts = preview.GetProperty("totals");
        Assert.Equal(vat, amounts.GetProperty("vat").GetString());
        Assert.Equal(total, amounts.GetProperty("total").GetString());
        Assert.Equal("20", amounts.GetProperty("statutoryDiscount").GetString());
        Assert.Equal("3.6", amounts.GetProperty("incomeWithholding").GetString());
        Assert.Equal(due, amounts.GetProperty("amountDue").GetString());
        using var pdf = await Mutate(owner, basePath + "/pdf-preview", input);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        using var previewFile = PdfReader.Open(await pdf.Content.ReadAsStreamAsync(), PdfDocumentOpenMode.Import);
        Assert.True(previewFile.PageCount > 0);
        Assert.Equal(before, await Balance(owner, f.Subscriber));

        var posted = await CommitDocument(owner, f, type, input, preview);
        var invoicePath = basePath + "/" + posted.GetProperty("id").GetGuid();
        Assert.Equal("SI-000020", posted.GetProperty("number").GetString());
        var record = await Json(owner, invoicePath);
        var header = record.GetProperty("header");
        Assert.False(header.TryGetProperty("statutoryIdentity", out _));
        Assert.Equal("QA123", header.GetProperty("cwt").GetProperty("atc").GetString());
        Assert.Equal(payment, header.GetProperty("salePayment").GetString());
        Assert.Equal("QA-PTI-FIXTURE", header.GetProperty("invoicePermit").GetProperty("permitNumber").GetString());
        Assert.Contains(record.GetProperty("audit").EnumerateArray(), x => x.GetProperty("action").GetString() == "Documents.CreditableWithholdingRecorded");
        await Db(async db =>
        {
            var id = posted.GetProperty("id").GetGuid();
            var pinned = await db.Set<FiscalDocumentSnapshot>().Where(x => x.DocumentId == id).Select(x => x.Header).SingleAsync();
            var identity = DocumentRules.Read<DocumentHeader>(pinned).StatutoryIdentity;
            Assert.Equal("QA-BUYER-ID", identity!.IdNumber);
            Assert.Equal(3, Assert.Single(identity.Signature!).Length);
        });
        var exhausted = await DocPreview(owner, f, type, input);
        Assert.Contains("approved serial range", exhausted.GetProperty("permitBlock").GetString());
        await Expect(Mutate(owner, basePath + "/commit", Operation(input, exhausted)), HttpStatusCode.Conflict);
        Assert.Equal(before - 1, await Balance(owner, f.Subscriber));
        await Expect(Mutate(vendor, permitPath, permit with { ExpectedRevision = 1 }, HttpMethod.Put), HttpStatusCode.BadRequest);
        await Expect(Mutate(vendor, permitPath, permit with { ExpectedRevision = 1, PermitNumber = "QA-NEW-PTI", LastSerial = 25 }, HttpMethod.Put),
            HttpStatusCode.OK);
        Assert.Equal("SI-000021", (await Json(vendor, permitPath)).GetProperty("nextInvoiceNumber").GetString());
        var afterChange = await Json(owner, invoicePath);
        Assert.Equal("QA-PTI-FIXTURE", afterChange.GetProperty("header").GetProperty("invoicePermit").GetProperty("permitNumber").GetString());
    }
}
