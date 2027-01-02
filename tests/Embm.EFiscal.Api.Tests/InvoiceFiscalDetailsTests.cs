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
    public async Task LinkedCreditsReverseWithholdingAndCloseTheOriginalLine()
    {
        using var owner = await BillingBuyer();
        var fixture = await PaidCompany(owner, "WITHHELD-RETURN");
        var invoice = Input(fixture, "SalesInvoice");
        invoice = invoice with
        {
            Lines = [invoice.Lines![0] with { Quantity = "3", UnitPrice = "112", VatPricing = "Inclusive", WhtRate = 1m }],
            CreditableVatWithholding = true
        };
        var posted = await CommitDocument(owner, fixture, "SalesInvoice", invoice,
            await DocPreview(owner, fixture, "SalesInvoice", invoice));
        var id = posted.GetProperty("id").GetGuid();
        var sourcePath = fixture.Path + $"/CreditMemo/customer-sources?customer={invoice.CustomerId}&branch={invoice.BranchId}&on={invoice.Date:yyyy-MM-dd}";
        Assert.Contains((await Json(owner, sourcePath)).EnumerateArray(),
            choice => choice.GetProperty("id").GetString() == id.ToString());
        var original = await Json(owner, fixture.Path + $"/SalesInvoice/{id}/source-lines");
        var line = original.GetProperty("lines")[0];
        Assert.True(line.GetProperty("eligibleForCredit").GetBoolean());
        var credit = Input(fixture, "CreditMemo") with
        {
            SourceDocumentId = id, AdjustmentKind = "Return", AdjustmentReason = "Synthetic return",
            Lines = [new(fixture.Item, fixture.Unit, "1", null, null, null, null, SourceLineId: line.GetProperty("id").GetGuid())]
        };
        var partial = await DocPreview(owner, fixture, "CreditMemo", credit);
        Assert.Equal("1", partial.GetProperty("totals").GetProperty("incomeWithholding").GetString());
        Assert.Equal("5", partial.GetProperty("totals").GetProperty("vatWithholding").GetString());
        Assert.Equal("106", partial.GetProperty("totals").GetProperty("amountDue").GetString());
        await CommitDocument(owner, fixture, "CreditMemo", credit, partial);

        credit = credit with { Lines = [credit.Lines![0] with { Quantity = "2" }] };
        var final = await DocPreview(owner, fixture, "CreditMemo", credit);
        Assert.Equal("2", final.GetProperty("totals").GetProperty("incomeWithholding").GetString());
        Assert.Equal("10", final.GetProperty("totals").GetProperty("vatWithholding").GetString());
        Assert.Equal("212", final.GetProperty("totals").GetProperty("amountDue").GetString());
        await CommitDocument(owner, fixture, "CreditMemo", credit, final);
        Assert.Empty((await Json(owner, sourcePath)).EnumerateArray());
        await Expect(Mutate(owner, fixture.Path + "/CreditMemo/preview", credit), HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("VAT", "VAT", "VATable", 12)]
    [InlineData("ZRT", "VAT", "ZeroRated", 0)]
    [InlineData("EXT", "VAT", "VATExempt", 0)]
    [InlineData("NVT", "NonVAT", "NonVAT", 0)]
    public void BuiltInVatCodesCalculateWithoutCompanyTaxRecords(string code, string seller, string classification, int expectedVat)
    {
        var tax = FinancialRules.BuiltInVat(code, seller, new(2026, 12, 15), "Goods", null,
            null, requireVatBasis: false);
        var line = new CalculationLine(new MasterRecord(), new PriceSelection(100m, Guid.NewGuid(), 1m, null, null), tax, 1m, 100m);
        var amounts = FinancialMath.Tax(line, 2);
        Assert.Equal(classification, tax.Classification);
        Assert.Equal(code, tax.Rule.Code);
        Assert.Equal((decimal)expectedVat, amounts.Vat);
        Assert.Equal(100m + expectedVat, amounts.InvoiceTotal);
        Assert.Equal(code == "VAT" ? 100m : 0m, amounts.Taxable);
        Assert.Equal(code == "ZRT" ? 100m : 0m, amounts.ZeroRated);
        Assert.Equal(code == "EXT" ? 100m : 0m, amounts.Exempt);
        Assert.Equal(code == "NVT" ? 100m : 0m, amounts.NonVat);
    }

    [Fact]
    public void BuiltInVatCodesPreserveSellerAndTransactionChecks()
    {
        var date = new DateOnly(2026, 12, 15);
        Assert.Throws<MasterValidation>(() => FinancialRules.BuiltInVat("NVT", "VAT", date, "Goods", null, null));
        Assert.Throws<MasterValidation>(() => FinancialRules.BuiltInVat("VAT", "NonVAT", date, "Goods", null, null));
        Assert.Throws<MasterValidation>(() => FinancialRules.BuiltInVat("ZRT", "NonVAT", date, "Goods", null, "Basis"));
        Assert.Throws<MasterValidation>(() => FinancialRules.BuiltInVat("ZRT", "VAT", date, "Goods", null, null));
        Assert.Throws<MasterValidation>(() => FinancialRules.BuiltInVat("EXT", "VAT", date, "Goods", null, null));
        Assert.Equal("ZRT", FinancialRules.BuiltInVat("ZRT", "VAT", date, "Goods", null, null, requireVatBasis: false).Rule.Code);
        Assert.Equal("EXT", FinancialRules.BuiltInVat("EXT", "VAT", date, "Goods", null, null, requireVatBasis: false).Rule.Code);
        Assert.Throws<MasterValidation>(() => FinancialRules.BuiltInVat("NVT", "VAT", date, "Goods", null, null, requireVatBasis: false));
        Assert.Throws<MasterValidation>(() => FinancialRules.BuiltInVat("INVALID", "VAT", date, "Goods", null, null));
        var export = new EligibilityProof("DirectExport", null, false, false, true, true, false);
        Assert.Equal("ZRT", FinancialRules.BuiltInVat("ZRT", "VAT", date, "Goods", export, null).Rule.Code);
        Assert.Throws<MasterValidation>(() => FinancialRules.BuiltInVat("ZRT", "VAT", date, "Services", export, null));
    }

    [PostgresFact]
    public async Task BuiltInVatCodesWorkOnInvoiceWithoutTaxGroup()
    {
        using var owner = await BillingBuyer();
        var company = await PaidCompany(owner, "BUILTIN-VAT");
        var master = MasterPath(company.Subscriber, company.Company);
        var item = await Add(owner, master, "items", "NO-TAX-GROUP", new { itemType = "Goods", unit = company.Unit, price = "100" });
        var invoice = Input(company, "SalesInvoice");
        var line = invoice.Lines![0] with { ItemId = item, UnitPrice = "100", TaxGroupId = null, VatPricing = "Exclusive" };
        var preview = await DocPreview(owner, company, "SalesInvoice", invoice with
        {
            Lines = [line with { VatCode = "VAT" }, line with { VatCode = "ZRT" },
                line with { VatCode = "EXT" }]
        });
        var totals = preview.GetProperty("totals");
        Assert.Equal("100", totals.GetProperty("vatableSales").GetString());
        Assert.Equal("100", totals.GetProperty("zeroRatedSales").GetString());
        Assert.Equal("100", totals.GetProperty("vatExemptSales").GetString());
        Assert.Equal("12", totals.GetProperty("vat").GetString());
        Assert.Equal("312", totals.GetProperty("total").GetString());
        var defaultPreview = await DocPreview(owner, company, "SalesInvoice", invoice with { Lines = [line] });
        Assert.Equal("112", defaultPreview.GetProperty("totals").GetProperty("total").GetString());
    }

    [PostgresFact]
    public async Task FixedLineWhtAndCreditableVatWithholdingCalculateIndependently()
    {
        using var owner = await BillingBuyer();
        var company = await PaidCompany(owner, "FIXED-WHT");
        var invoice = Input(company, "SalesInvoice");
        var line = invoice.Lines![0] with { UnitPrice = "112", VatPricing = "Inclusive", TaxGroupId = null, VatCode = "VAT" };
        var selected = invoice with
        {
            Lines = [line with { WhtRate = 0.5m }, line with { WhtRate = 2m }, line],
            CreditableVatWithholding = true
        };
        var preview = await DocPreview(owner, company, "SalesInvoice", selected);
        var totals = preview.GetProperty("totals");
        Assert.Equal("2.5", totals.GetProperty("incomeWithholding").GetString());
        Assert.Equal("15", totals.GetProperty("vatWithholding").GetString());
        Assert.Equal("318.5", totals.GetProperty("amountDue").GetString());
        foreach (var entry in preview.GetProperty("lines").EnumerateArray())
            Assert.Equal("5", entry.GetProperty("vatWithholding").GetString());
        await Expect(Mutate(owner, company.Path + "/SalesInvoice/preview",
            selected with { Lines = [line with { VatCode = "INVALID" }] }), HttpStatusCode.BadRequest);
        await Expect(Mutate(owner, company.Path + "/SalesInvoice/preview",
            selected with { Lines = [line with { WhtRate = 3m }] }), HttpStatusCode.BadRequest);
    }

    [PostgresFact]
    public async Task SalesOrderAppliesManualDiscountsBuiltInVatAndWithholding()
    {
        using var owner = await BillingBuyer();
        var company = await PaidCompany(owner, "ORDER-WHT");
        var master = MasterPath(company.Subscriber, company.Company);
        var term = await Add(owner, master, "payment-terms", "NET30",
            new { days = "30", method = "CalendarDays" });
        var usd = await Add(owner, master, "currencies", "USD", new { precision = "2" });
        await Add(owner, master, "exchange-rates", "USD-ORDER", new { currency = usd, rate = "58.50", date = "2026-11-01", source = "Synthetic rate" });
        var orderClass = await Add(owner, master, "dimensions", "ORDER", new { dimensionType = "Class" });
        var invoiceClass = await Add(owner, master, "dimensions", "INVOICE", new { dimensionType = "Class" });
        var order = Input(company, "SalesOrder");
        var line = order.Lines![0] with { TaxGroupId = null, DiscountGroupIds = [] };
        var selected = order with
        {
            CreditableVatWithholding = true,
            AllowPartial = true,
            PaymentTermId = term,
            ClassId = orderClass,
            PurchaseOrderReference = "ORDER-REFERENCE",
            Lines = [line with { VatPricing = "Inclusive", VatCode = "VAT", UnitPrice = "112", WhtRate = 2m, ManualDiscount = new("Percentage", "10") },
                line with { VatPricing = "Exclusive", VatCode = "VAT", UnitPrice = "100", ManualDiscount = new("Fixed", "15") }]
        };
        var before = await Balance(owner, company.Subscriber);
        var preview = await DocPreview(owner, company, "SalesOrder", selected);
        var totals = preview.GetProperty("totals");
        Assert.Equal("175", totals.GetProperty("vatableSales").GetString());
        Assert.Equal("1.8", totals.GetProperty("incomeWithholding").GetString());
        Assert.Equal("8.75", totals.GetProperty("vatWithholding").GetString());
        Assert.Equal("185.45", totals.GetProperty("amountDue").GetString());
        var saved = await CommitDocument(owner, company, "SalesOrder", selected, preview);
        Assert.Equal(before, await Balance(owner, company.Subscriber));
        var savedSource = await Json(owner, company.Path + "/SalesOrder/" + saved.GetProperty("id").GetGuid() + "/source-lines");
        var savedLine = savedSource.GetProperty("lines")[0];
        Assert.Equal("VAT", savedLine.GetProperty("vatCodeSelection").GetString());
        Assert.Equal("10", savedLine.GetProperty("manualDiscount").GetProperty("value").GetString());
        Assert.Equal("1.8", savedLine.GetProperty("incomeWithholding").GetString());
        var defaults = savedSource.GetProperty("invoiceDefaults");
        Assert.True(defaults.GetProperty("creditableVatWithholding").GetBoolean());
        Assert.Equal(term, defaults.GetProperty("paymentTermId").GetGuid());
        Assert.Equal("ORDER-REFERENCE", defaults.GetProperty("purchaseOrderReference").GetString());
        Assert.Equal(2m, savedLine.GetProperty("whtRate").GetDecimal());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, savedSource.GetProperty("lines")[1].GetProperty("whtRate").ValueKind);
        var invoice = Input(company, "SalesInvoice") with
        {
            SourceDocumentId = saved.GetProperty("id").GetGuid(),
            PaymentTermId = defaults.GetProperty("paymentTermId").GetGuid(),
            CreditableVatWithholding = defaults.GetProperty("creditableVatWithholding").GetBoolean(),
            Lines = [line with { SourceLineId = savedLine.GetProperty("id").GetGuid(), Quantity = "0.5",
                UnitPrice = savedLine.GetProperty("unitPrice").GetString(), VatCode = savedLine.GetProperty("vatCodeSelection").GetString(),
                WhtRate = savedLine.GetProperty("whtRate").GetDecimal(), ManualDiscount = new("Percentage", "10") }]
        };
        var linkedPreview = await DocPreview(owner, company, "SalesInvoice", invoice);
        Assert.Equal("2026-12-01", linkedPreview.GetProperty("dueDate").GetString());
        var invoiceTotals = linkedPreview.GetProperty("totals");
        Assert.Equal("0.9", invoiceTotals.GetProperty("incomeWithholding").GetString());
        Assert.Equal("2.25", invoiceTotals.GetProperty("vatWithholding").GetString());
        Assert.Equal("47.25", invoiceTotals.GetProperty("amountDue").GetString());
        Assert.Equal(before, await Balance(owner, company.Subscriber));

        var edited = invoice with
        {
            ClassId = invoiceClass, KeepSourceClass = false, CreditableVatWithholding = false, SalePayment = "Cash",
            PaymentTermId = null, Remarks = "Invoice-specific note",
            Lines = [invoice.Lines![0] with { VatPricing = "Exclusive", UnitPrice = "100", WhtRate = 5m, ManualDiscount = null }]
        };
        var editedPreview = await DocPreview(owner, company, "SalesInvoice", edited);
        Assert.Equal("Cash", editedPreview.GetProperty("salePayment").GetString());
        var editedTotals = editedPreview.GetProperty("totals");
        Assert.Equal("2.5", editedTotals.GetProperty("incomeWithholding").GetString());
        Assert.Equal("0", editedTotals.GetProperty("vatWithholding").GetString());
        Assert.Equal("53.5", editedTotals.GetProperty("amountDue").GetString());
        var foreignCurrency = edited with
        {
            Currency = "USD",
            Lines = [edited.Lines![0] with { WhtRate = null, UnitPrice = "10" }]
        };
        var foreignPreview = await DocPreview(owner, company, "SalesInvoice", foreignCurrency);
        Assert.Equal("USD", foreignPreview.GetProperty("currency").GetString());
        Assert.Equal(saved.GetProperty("id").GetGuid(), foreignPreview.GetProperty("sourceDocumentId").GetGuid());
        Assert.Equal("5.6", foreignPreview.GetProperty("totals").GetProperty("amountDue").GetString());
        await Expect(Mutate(owner, company.Path + "/SalesInvoice/preview", foreignCurrency with
        {
            Lines = [foreignCurrency.Lines![0] with { UnitPrice = null }]
        }), HttpStatusCode.BadRequest);
        var committed = await CommitDocument(owner, company, "SalesInvoice", edited, editedPreview);
        var detail = await Json(owner, company.Path + "/SalesInvoice/" + committed.GetProperty("id").GetGuid());
        var header = detail.GetProperty("header");
        Assert.Equal(invoiceClass, header.GetProperty("class").GetProperty("id").GetGuid());
        Assert.Equal("Invoice-specific note", header.GetProperty("remarks").GetString());
        Assert.Equal(saved.GetProperty("number").GetString(), header.GetProperty("sourceNumber").GetString());
        Assert.Equal(saved.GetProperty("id").GetGuid(), committed.GetProperty("sourceDocumentId").GetGuid());

        using var invalid = await Mutate(owner, company.Path + "/SalesOrder/preview", order with
        {
            Lines = [line with { VatPricing = "Inclusive", VatCode = "EXT" },
                line with { VatCode = "VAT", ManualDiscount = new("Percentage", "101") }]
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var problem = System.Text.Json.JsonDocument.Parse(await invalid.Content.ReadAsStringAsync());
        var errors = problem.RootElement.GetProperty("errors");
        Assert.True(errors.TryGetProperty("lines[0].vatPricing", out _));
        Assert.True(errors.TryGetProperty("lines[1].manualDiscount", out _));
    }

    [PostgresFact]
    public async Task BuyerConfirmedWithholdingUsesOnlyCoveredLines()
    {
        using var owner = await BillingBuyer();
        var company = await PaidCompany(owner, "CWTLINES");
        var invoice = Input(company, "SalesInvoice");
        var first = invoice.Lines![0];
        invoice = invoice with
        {
            Lines = [first, first with { ExcludeFromCwt = true }],
            Cwt = new("buyer-confirmed", true, "QA123", "Synthetic withholding", "2", "100", "QA-REFERENCE")
        };
        var preview = await DocPreview(owner, company, "SalesInvoice", invoice);
        var lines = preview.GetProperty("lines");
        Assert.Equal("2", lines[0].GetProperty("incomeWithholding").GetString());
        Assert.Equal("0", lines[1].GetProperty("incomeWithholding").GetString());
        await Expect(Mutate(owner, company.Path + "/SalesInvoice/preview",
            invoice with { Cwt = invoice.Cwt! with { TaxBase = "101" } }), HttpStatusCode.BadRequest);
    }

    [PostgresFact]
    public async Task InvoiceVatPricingAndCompanyEwtUseTheAuthoritativeNetSalesBase()
    {
        using var owner = await BillingBuyer();
        var company = await PaidCompany(owner, "VAT-PRICING");
        var master = MasterPath(company.Subscriber, company.Company);
        var account = await Add(owner, master, "accounts", "EWT-RECEIVABLE", new { accountType = "Asset" });
        var ewt = await Add(owner, master, "ewt-codes", "EWT-TEST", new
        {
            description = "Synthetic qualifying payment", atc = "QA100", percentage = "1", account, effectiveFrom = "2026-01-01"
        });
        var choices = (await Json(owner, company.Path + "/SalesInvoice/options?date=2026-12-01"))
            .GetProperty("cwtChoices").EnumerateArray();
        Assert.Contains(choices, x => x.GetProperty("id").GetString() == ewt.ToString() &&
            x.GetProperty("atc").GetString() == "QA100");
        var input = Input(company, "SalesInvoice") with { Date = new(2026, 12, 1) };
        var template = input.Lines![0] with { UnitPrice = "112000" };
        var before = await Balance(owner, company.Subscriber);
        foreach (var (pricing, basis, outputVat, withheld, invoiceTotal, due) in new[]
        {
            ("Inclusive", "100000", "12000", "1000", "112000", "111000"),
            ("Exclusive", "112000", "13440", "1120", "125440", "124320")
        })
        {
            var form = input with
            {
                Lines = [template with { VatPricing = pricing }],
                Cwt = new(ewt.ToString(), true, "QA100", "Synthetic qualifying payment", "1", basis, "QA-EWT-REFERENCE")
            };
            var review = await DocPreview(owner, company, "SalesInvoice", form);
            var totals = review.GetProperty("totals");
            var selectedLines = form with
            {
                Lines = [form.Lines![0], form.Lines[0] with { ExcludeFromCwt = true }],
                Cwt = form.Cwt! with { UseSelectedLines = true, TaxBase = null, Reference = null }
            };
            var automatic = await DocPreview(owner, company, "SalesInvoice", selectedLines);
            Assert.Equal(withheld, automatic.GetProperty("totals").GetProperty("incomeWithholding").GetString());
            Assert.Equal(withheld, automatic.GetProperty("lines")[0].GetProperty("incomeWithholding").GetString());
            Assert.Equal("0", automatic.GetProperty("lines")[1].GetProperty("incomeWithholding").GetString());
            await Expect(Mutate(owner, company.Path + "/SalesInvoice/preview",
                selectedLines with { Cwt = selectedLines.Cwt! with { BuyerConfirmed = false } }), HttpStatusCode.BadRequest);
            await Expect(Mutate(owner, company.Path + "/SalesInvoice/preview",
                selectedLines with { Cwt = selectedLines.Cwt! with { TaxBase = basis } }), HttpStatusCode.BadRequest);
            foreach (var (field, expected) in new[] { ("netSales", basis), ("vat", outputVat),
                ("incomeWithholding", withheld), ("total", invoiceTotal), ("amountDue", due) })
                Assert.Equal(expected, totals.GetProperty(field).GetString());
            await Expect(Mutate(owner, company.Path + "/SalesInvoice/preview",
                form with { Cwt = form.Cwt! with { Atc = "MISMATCH" } }), HttpStatusCode.BadRequest);
        }
        var category = await Add(owner, master, "item-categories", "PUBLICATION", new { description = "Synthetic qualifying publications" });
        var exemption = await Add(owner, master, "tax-groups", "BOOK-EXEMPT", new
        {
            classification = "VATExempt", rounding = "HalfAway", effectiveFrom = "2026-01-01", category,
            authority = RegulatoryCatalog.Books, companyAuthorized = true, components = Array.Empty<object>()
        });
        var book = await Add(owner, master, "items", "BOOK", new
        {
            itemType = "Goods", unit = company.Unit, price = "100000", taxGroup = exemption, category
        });
        var mixed = await DocPreview(owner, company, "SalesInvoice", input with
        {
            Lines = [template with { VatPricing = "Inclusive" }, template with
            {
                ItemId = book, UnitPrice = null, TaxGroupId = exemption,
                Eligibility = new("CoveredPublication", null, false, false, true, true, false)
            }]
        });
        Assert.Equal("100000", mixed.GetProperty("totals").GetProperty("vatableSales").GetString());
        Assert.Equal("100000", mixed.GetProperty("totals").GetProperty("vatExemptSales").GetString());
        Assert.Equal("212000", mixed.GetProperty("totals").GetProperty("total").GetString());
        Assert.Equal(before, await Balance(owner, company.Subscriber));
    }

    [PostgresFact]
    public async Task MedalOfValorPresetRetainsOriginalVatInSalesOrdersAndInvoices()
    {
        using var owner = await BillingBuyer();
        var company = await PaidCompany(owner, "MOV-VAT");
        var master = MasterPath(company.Subscriber, company.Company);
        var customer = await Add(owner, master, "customers", "MOV-BUYER", new
        {
            classification = "Individual", email = "eligible@example.test"
        });
        var item = await Add(owner, master, "items", "MOV-MEDICINE", new
        {
            itemType = "Goods", unit = company.Unit, price = "11200"
        });
        var preset = (await Json(owner, master)).GetProperty("lineDiscountPresets").EnumerateArray()
            .Single(x => x.GetProperty("code").GetString() == "MOV").GetProperty("transactionId").GetGuid();

        foreach (var type in new[] { "SalesOrder", "SalesInvoice" })
        foreach (var (pricing, unitPrice) in new[] { ("Inclusive", "11200"), ("Exclusive", "10000") })
        {
            var input = Input(company, type) with
            {
                CustomerId = customer,
                AttestedStatutoryIdNumber = "SYNTHETIC-MOV-ID",
                Lines = [new(item, company.Unit, "10", unitPrice, null, [preset], null, VatPricing: pricing, VatCode: "VAT")]
            };
            var preview = await DocPreview(owner, company, type, input);
            var totals = preview.GetProperty("totals");
            Assert.Equal("20000", totals.GetProperty("statutoryDiscount").GetString());
            Assert.Equal("80000", totals.GetProperty("vatableSales").GetString());
            Assert.Equal("0", totals.GetProperty("vatExemptSales").GetString());
            Assert.Equal("12000", totals.GetProperty("vat").GetString());
            Assert.Equal("92000", totals.GetProperty("amountDue").GetString());
            Assert.Equal("92000", preview.GetProperty("lines")[0].GetProperty("total").GetString());
        }
    }

    [PostgresFact]
    public async Task CompanyFiscalOptionsCannotBeReadOrAppliedOutsideTheirCompany()
    {
        using var owner = await BillingBuyer();
        using var otherOwner = await BillingBuyer();
        var first = await PaidCompany(owner, "PRIVATE-FISCAL");
        var other = await PaidCompany(otherOwner, "OTHER-FISCAL");
        var sibling = await CreateCompany(owner, first.Subscriber, "SIBLING-FISCAL");
        var siblingBranch = (await Json(owner, "/api/workspace")).GetProperty("active").GetProperty("branchId").GetGuid();
        var siblingCompany = await ConfigureDocumentCompany(owner, first.Subscriber, sibling, siblingBranch);
        var master = MasterPath(first.Subscriber, first.Company);
        var vat = await Add(owner, master, "tax-groups", "LOCAL-VAT", Vat("Exclusive", "2026-01-01"));
        var discount = await Add(owner, master, "discount-groups", "LOCAL-DISCOUNT", new
        {
            category = "Commercial", method = "Percentage", amount = "5", scope = "Line", priority = "10",
            combination = "Exclusive", taxTreatment = "ReduceBase", effectiveFrom = "2026-01-01"
        });
        var cwt = await Add(owner, master, "tax-groups", "LOCAL-CWT", new
        {
            classification = "Other", treatment = "Exclusive", rounding = "HalfAway",
            effectiveFrom = "2026-10-01", effectiveThrough = "2026-11-30",
            components = new[] { new { kind = "CreditableWithholding", basis = "NetSales", rate = "2" } }
        });
        async Task<JsonElement.ArrayEnumerator> Options(HttpClient client, DocumentFixture company, string date) =>
            (await Json(client, company.Path + "/SalesInvoice/options?date=" + date)).GetProperty("cwtChoices").EnumerateArray();
        var option = Assert.Single(await Options(owner, first, "2026-11-01"), x => x.GetProperty("id").GetString() == cwt.ToString());
        Assert.Equal(2m, option.GetProperty("rate").GetDecimal());
        Assert.DoesNotContain(await Options(owner, first, "2026-12-01"), x => x.GetProperty("id").GetString() == cwt.ToString());
        const string type = "SalesInvoice";
        var selection = new CwtInput(cwt.ToString(), true, "QA123", "Synthetic classification", "2", "95", "QA-REFERENCE");
        var original = Input(first, type);
        var invoice = original with { Cwt = selection, Lines = [original.Lines![0] with { TaxGroupId = vat, DiscountGroupIds = [discount] }] };
        var basePreview = await DocPreview(owner, first, type, invoice with
        {
            Cwt = null,
            Lines = [invoice.Lines![0], invoice.Lines[0] with { ExcludeFromCwt = true }]
        });
        Assert.Equal("95", basePreview.GetProperty("coveredCwtSales").GetString());
        Assert.Equal("190", basePreview.GetProperty("totals").GetProperty("netSales").GetString());
        Assert.Equal("0", basePreview.GetProperty("totals").GetProperty("incomeWithholding").GetString());
        var quote = await DocPreview(owner, first, type, invoice);
        var amounts = quote.GetProperty("totals");
        Assert.Equal("5", amounts.GetProperty("commercialDiscount").GetString());
        Assert.Equal("11.4", amounts.GetProperty("vat").GetString());
        Assert.Equal("1.9", amounts.GetProperty("incomeWithholding").GetString());
        Assert.Equal("104.5", amounts.GetProperty("amountDue").GetString());
        var posted = await CommitDocument(owner, first, type, invoice, quote);
        var header = (await Json(owner, first.Path + "/SalesInvoice/" + posted.GetProperty("id").GetGuid())).GetProperty("header");
        Assert.Equal(1, header.GetProperty("cwt").GetProperty("companyRuleRevision").GetInt32());

        foreach (var (client, company) in new[] { (owner, siblingCompany), (otherOwner, other) })
        {
            var localMaster = MasterPath(company.Subscriber, company.Company);
            foreach (var (kind, id) in new[] { ("tax-groups", vat), ("tax-groups", cwt), ("discount-groups", discount) })
            {
                Assert.Empty((await Json(client, localMaster + "/" + kind + "?q=LOCAL")).GetProperty("items").EnumerateArray());
                Assert.Empty((await Json(client, localMaster + "/" + kind + "/lookup?q=LOCAL&include=" + id)).EnumerateArray());
                await Expect(client.GetAsync(localMaster + "/" + kind + "/" + id), HttpStatusCode.NotFound);
            }
            Assert.DoesNotContain(await Options(client, company, "2026-11-01"), x => x.GetProperty("id").GetString() == cwt.ToString());
            var input = Input(company, type);
            var line = input.Lines![0];
            var path = company.Path + "/SalesInvoice/preview";
            await Expect(Mutate(client, path, input with { Cwt = selection }), HttpStatusCode.BadRequest);
            await Expect(Mutate(client, path, input with { Lines = [line with { TaxGroupId = vat }] }), HttpStatusCode.BadRequest);
            await Expect(Mutate(client, path, input with { Lines = [line with { DiscountGroupIds = [discount] }] }), HttpStatusCode.BadRequest);
        }
    }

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
        var prefix = vatStatus == "VAT" ? "HQ-" : "SI-";
        var permit = new InvoicePermitInput(0, "QA-PTI-FIXTURE", today.AddDays(-1), today, today.AddDays(30),
            prefix, 6, 20, 20, "QA-ATP-FIXTURE", today.AddDays(-1), "QA-ACCREDITATION", ConfigureNumbering: true,
            Ocn: "QA-OCN", BranchId: vatStatus == "VAT" ? f.Branch : null);
        var scopePath = permitPath + (permit.BranchId is Guid branch ? "?branchId=" + branch : "");
        await Expect(Mutate(owner, permitPath, permit, HttpMethod.Put), HttpStatusCode.Forbidden);
        await Expect(Mutate(vendor, permitPath.Replace(f.Company.ToString(), Guid.NewGuid().ToString()), permit, HttpMethod.Put),
            HttpStatusCode.NotFound);
        await Expect(Mutate(vendor, permitPath, permit with { LastSerial = 1_000_000 }, HttpMethod.Put), HttpStatusCode.BadRequest);
        await Expect(Mutate(vendor, permitPath, permit, HttpMethod.Put), HttpStatusCode.OK);
        await Expect(Mutate(vendor, permitPath, permit, HttpMethod.Put), HttpStatusCode.Conflict);
        Assert.Equal(prefix + "000020", (await Json(vendor, scopePath)).GetProperty("nextInvoiceNumber").GetString());

        if (vatStatus == "NonVAT")
            await Expect(Mutate(vendor, $"/api/vendor/onboarding/{f.Subscriber}/companies/{f.Company}/taxpayer",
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
        var preset = (await Json(owner, master)).GetProperty("lineDiscountPresets").EnumerateArray()
            .Single(x => x.GetProperty("eligibilityCategory").GetString() == category).GetProperty("transactionId").GetGuid();
        var direct = input with { Lines = [input.Lines![0] with { DiscountGroupIds = [preset] }] };
        await Expect(Mutate(owner, basePath + "/preview", direct), HttpStatusCode.BadRequest);
        var authorized = direct.Lines![0] with { Eligibility = direct.Lines[0].Eligibility! with { AuthorizedItemId = item } };
        var incomplete = direct with { Lines = [authorized with { Eligibility = authorized.Eligibility! with { SupportingEvidenceChecked = false } }] };
        await Expect(Mutate(owner, basePath + "/preview", incomplete), HttpStatusCode.BadRequest);
        var directInvoice = await DocPreview(owner, f, type, direct with { Lines = [authorized] });
        Assert.Equal("20", directInvoice.GetProperty("totals").GetProperty("statutoryDiscount").GetString());
        var directOrder = await DocPreview(owner, f, "SalesOrder", Input(f, "SalesOrder") with { Date = today, CustomerId = customer, Lines = [authorized] });
        Assert.Equal("20", directOrder.GetProperty("totals").GetProperty("statutoryDiscount").GetString());
        var soloPreset = (await Json(owner, master)).GetProperty("lineDiscountPresets").EnumerateArray()
            .Single(x => x.GetProperty("eligibilityCategory").GetString() == "SoloParent").GetProperty("transactionId").GetGuid();
        var soloLine = authorized with { DiscountGroupIds = [soloPreset], Eligibility = authorized.Eligibility! with { Category = "SoloParent" } };
        var soloInvoice = direct with { Lines = [soloLine], Cwt = null, StatutoryIdentity = input.StatutoryIdentity! with { Category = "SoloParent" } };
        await Expect(Mutate(owner, basePath + "/preview", soloInvoice), HttpStatusCode.BadRequest);
        var eligibleSolo = soloLine with { Eligibility = soloLine.Eligibility! with { ProgramRequirementsChecked = true } };
        var soloQuote = await DocPreview(owner, f, type, soloInvoice with { Lines = [eligibleSolo] });
        Assert.Equal("10", soloQuote.GetProperty("totals").GetProperty("statutoryDiscount").GetString());
        var compactLine = authorized with { Quantity = "1", Eligibility = null };
        var compact = direct with { AttestedStatutoryIdNumber = "   ", StatutoryIdentity = null, Cwt = null, Lines = [compactLine] };
        await Expect(Mutate(owner, basePath + "/preview", compact), HttpStatusCode.BadRequest);
        compact = compact with { AttestedStatutoryIdNumber = "QA-BUYER-ID" };
        var compactPreview = await DocPreview(owner, f, type, compact);
        Assert.Equal("20", compactPreview.GetProperty("totals").GetProperty("statutoryDiscount").GetString());
        var signedCompact = await DocPreview(owner, f, type, compact with { StatutoryIdentity = input.StatutoryIdentity });
        Assert.Equal(compactPreview.GetProperty("confirmation").GetString(), signedCompact.GetProperty("confirmation").GetString());
        var compactOrder = Input(f, "SalesOrder") with { Date = today, CustomerId = customer, Lines = [compactLine],
            AttestedStatutoryIdNumber = "QA-BUYER-ID" };
        var orderPreview = await DocPreview(owner, f, "SalesOrder", compactOrder);
        Assert.Equal("20", orderPreview.GetProperty("totals").GetProperty("statutoryDiscount").GetString());
        await Expect(Mutate(owner, basePath + "/preview", compact with { CustomerId = f.Customer }), HttpStatusCode.BadRequest);
        var before = await Balance(owner, f.Subscriber);
        var preview = await DocPreview(owner, f, type, input);
        var unsigned = input with { StatutoryIdentity = input.StatutoryIdentity! with { Signature = [] } };
        var unsignedPreview = await DocPreview(owner, f, type, unsigned);
        Assert.Equal(preview.GetProperty("totals").GetRawText(), unsignedPreview.GetProperty("totals").GetRawText());
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("permitBlock").ValueKind);
        Assert.Equal(payment, preview.GetProperty("salePayment").GetString());
        Assert.Equal(today.AddDays(payment == "Cash" ? 0 : 15).ToString("yyyy-MM-dd"), preview.GetProperty("dueDate").GetString());
        var amounts = preview.GetProperty("totals");
        Assert.Equal(vat, amounts.GetProperty("vat").GetString());
        Assert.Equal(total, amounts.GetProperty("total").GetString());
        Assert.Equal("20", amounts.GetProperty("statutoryDiscount").GetString());
        Assert.Equal("3.6", amounts.GetProperty("incomeWithholding").GetString());
        Assert.Equal(due, amounts.GetProperty("amountDue").GetString());
        using var pdf = await Mutate(owner, basePath + "/pdf-preview", unsigned);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        if (Environment.GetEnvironmentVariable("EFISCAL_PHASE6_PDF_OUTPUT") is { Length: > 0 } output)
        {
            Directory.CreateDirectory(output);
            await File.WriteAllBytesAsync(Path.Combine(output, "statutory-permit-" + vatStatus + ".pdf"), await pdf.Content.ReadAsByteArrayAsync());
        }
        using var previewFile = PdfReader.Open(await pdf.Content.ReadAsStreamAsync(), PdfDocumentOpenMode.Import);
        Assert.True(previewFile.PageCount > 0);
        Assert.Equal(before, await Balance(owner, f.Subscriber));

        var posted = await CommitDocument(owner, f, type, unsigned, unsignedPreview);
        var invoicePath = basePath + "/" + posted.GetProperty("id").GetGuid();
        Assert.Equal(prefix + "000020", posted.GetProperty("number").GetString());
        var record = await Json(owner, invoicePath);
        var header = record.GetProperty("header");
        Assert.False(header.TryGetProperty("statutoryIdentity", out _));
        Assert.Equal("QA123", header.GetProperty("cwt").GetProperty("atc").GetString());
        Assert.Equal(payment, header.GetProperty("salePayment").GetString());
        Assert.Equal("QA-PTI-FIXTURE", header.GetProperty("invoicePermit").GetProperty("permitNumber").GetString());
        Assert.Equal("QA-OCN", header.GetProperty("invoicePermit").GetProperty("ocn").GetString());
        Assert.Contains(record.GetProperty("audit").EnumerateArray(), x => x.GetProperty("action").GetString() == "Documents.CreditableWithholdingRecorded");
        await Db(async db =>
        {
            var id = posted.GetProperty("id").GetGuid();
            var pinned = await db.Set<FiscalDocumentSnapshot>().Where(x => x.DocumentId == id).Select(x => x.Header).SingleAsync();
            var identity = DocumentRules.Read<DocumentHeader>(pinned).StatutoryIdentity;
            Assert.Equal("QA-BUYER-ID", identity!.IdNumber);
            Assert.Null(identity.Signature);
        });
        var exhausted = await DocPreview(owner, f, type, input);
        Assert.Contains("approved serial range", exhausted.GetProperty("permitBlock").GetString());
        await Expect(Mutate(owner, basePath + "/commit", Operation(input, exhausted)), HttpStatusCode.Conflict);
        Assert.Equal(before - 1, await Balance(owner, f.Subscriber));
        await Expect(Mutate(vendor, permitPath, permit with { ExpectedRevision = 1 }, HttpMethod.Put), HttpStatusCode.BadRequest);
        await Expect(Mutate(vendor, permitPath, permit with { ExpectedRevision = 1, PermitNumber = "QA-NEW-PTI", LastSerial = 25 }, HttpMethod.Put),
            HttpStatusCode.OK);
        Assert.Equal(prefix + "000021", (await Json(vendor, scopePath)).GetProperty("nextInvoiceNumber").GetString());
        var afterChange = await Json(owner, invoicePath);
        Assert.Equal("QA-PTI-FIXTURE", afterChange.GetProperty("header").GetProperty("invoicePermit").GetProperty("permitNumber").GetString());
    }
}
