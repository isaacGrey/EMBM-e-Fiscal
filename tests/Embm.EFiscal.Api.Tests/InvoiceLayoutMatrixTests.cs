using System.Net;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Tenants;
using PdfSharp.Pdf.IO;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed partial class IdentityTenantTests
{
    [PostgresFact]
    public async Task CurrentInvoicePreviewsUseCustomerEmailAndCoverTheFiveSalesLayouts()
    {
        using var vatOwner = await BillingBuyer();
        using var nonVatOwner = await BillingBuyer();
        var vat = await PaidCompany(vatOwner, "LAYOUT-VAT");
        var nonVat = await PaidCompany(nonVatOwner, "LAYOUT-NONVAT");
        var today = ManilaToday();
        using var admin = await ConnectorVendor(TenantEndpoints.OnboardClients);
        await Expect(Mutate(admin, $"/api/vendor/onboarding/{nonVat.Subscriber}/companies/{nonVat.Company}/taxpayer",
            new TaxpayerInput("000000000", "NonVAT", "001", today.AddDays(-1), null, null), HttpMethod.Put), HttpStatusCode.NoContent);
        var permit = new InvoicePermitInput(0, "PRACTICE-ONLY-PTI", today, today, today.AddDays(30),
            "SI-", 6, 1, 99, null, null, null, ConfigureNumbering: true);
        await Expect(Mutate(admin, $"/api/vendor/onboarding/{vat.Subscriber}/companies/{vat.Company}/invoice-permit",
            permit, HttpMethod.Put), HttpStatusCode.OK);
        var percentage = await Add(nonVatOwner, MasterPath(nonVat.Subscriber, nonVat.Company), "tax-groups", "PERCENTAGE", new
        {
            classification = "NonVAT", treatment = "Exclusive", rounding = "HalfAway", effectiveFrom = "2026-01-01",
            components = Array.Empty<object>(), authority = RegulatoryCatalog.NonVat, companyAuthorized = true, subjectToPercentageTax = true
        });

        DocumentLineInput Line(DocumentFixture company, string? code, string price = "100") =>
            new(company.Item, company.Unit, "1", price, null, [], null, VatPricing: "Exclusive", VatCode: code,
                VatBasis: code is "EXT" or "ZRT" ? "Synthetic documentary basis for preview testing" : null,
                ManualDiscount: new("Percentage", "5"));

        var mixed = Line(nonVat, null) with { TaxGroupId = percentage };
        var exempt = Line(nonVat, "EXT", "60") with { ManualDiscount = null };
        var cases = new (string Name, HttpClient Owner, DocumentFixture Company, string Payment, DocumentLineInput[] Lines,
            string Vatable, string Vat, string Exempt, string ZeroRated, string NonVat, string Amount)[]
        {
            ("B1", vatOwner, vat, "Cash", [Line(vat, "VAT")], "95", "11.4", "0", "0", "0", "106.4"),
            ("B2", nonVatOwner, nonVat, "Charge", [Line(nonVat, "NVT")], "0", "0", "0", "0", "95", "95"),
            ("B3", vatOwner, vat, "Charge", [Line(vat, "EXT")], "0", "0", "95", "0", "0", "95"),
            ("B4", vatOwner, vat, "Cash", [Line(vat, "ZRT")], "0", "0", "0", "95", "0", "95"),
            ("B5", nonVatOwner, nonVat, "Cash", [mixed, exempt], "0", "0", "60", "0", "95", "155")
        };
        const string recipient = "buyer@example.test";
        var vatBalance = await Balance(vatOwner, vat.Subscriber);
        var nonVatBalance = await Balance(nonVatOwner, nonVat.Subscriber);
        foreach (var example in cases)
        {
            var draft = Input(example.Company, "SalesInvoice") with
            {
                Date = today, SalePayment = example.Payment, Lines = example.Lines, Recipient = recipient
            };
            var review = await DocPreview(example.Owner, example.Company, "SalesInvoice", draft);
            Assert.Equal(example.Company.Customer, review.GetProperty("customerId").GetGuid());
            Assert.Equal(example.Payment, review.GetProperty("salePayment").GetString());
            Assert.Equal(recipient, review.GetProperty("recipient").GetString());
            Assert.Equal(example.Vatable, Total(review, "vatableSales"));
            Assert.Equal(example.Vat, Total(review, "vat"));
            Assert.Equal(example.Exempt, Total(review, "vatExemptSales"));
            Assert.Equal(example.ZeroRated, Total(review, "zeroRatedSales"));
            Assert.Equal(example.NonVat, Total(review, "nonVatSales"));
            Assert.Equal(example.Amount, Total(review, "amountDue"));
            Assert.Equal("5", Total(review, "commercialDiscount"));

            var endpoint = example.Company.Path + "/SalesInvoice";
            var email = await RequestJson(example.Owner, endpoint + "/email-preview", draft);
            Assert.True(email.GetProperty("preview").GetBoolean());
            Assert.Equal(recipient, email.GetProperty("recipient").GetString());
            using var response = await Mutate(example.Owner, endpoint + "/pdf-preview", draft);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
            var bytes = await response.Content.ReadAsByteArrayAsync();
            using var pdf = PdfReader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Import);
            Assert.Equal(1, pdf.PageCount);
            using var illustrated = await Mutate(vatOwner,
                vat.Path + "/template-preview/SalesInvoice?includeFiscalExamples=true&variant=" + example.Name);
            Assert.Equal(HttpStatusCode.OK, illustrated.StatusCode);
            using var illustration = PdfReader.Open(await illustrated.Content.ReadAsStreamAsync(), PdfDocumentOpenMode.Import);
            Assert.Equal(1, illustration.PageCount);
            if (Environment.GetEnvironmentVariable("EFISCAL_LAYOUT_MATRIX_OUTPUT") is { Length: > 0 } output)
            {
                Directory.CreateDirectory(output);
                await File.WriteAllBytesAsync(Path.Combine(output, example.Name + ".pdf"), bytes);
            }
        }
        Assert.Equal(vatBalance, await Balance(vatOwner, vat.Subscriber));
        Assert.Equal(nonVatBalance, await Balance(nonVatOwner, nonVat.Subscriber));
    }
}
