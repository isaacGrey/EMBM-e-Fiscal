using System.Net;
using System.Text.Json;
using Embm.EFiscal.Api.Modules.Connect;
using Embm.EFiscal.Api.Modules.Documents;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Embm.EFiscal.Api.Tests;

public sealed class AccountingSuiteTests
{
    [Fact]
    public void DraftUsesTheCommittedFivePercentItemDiscountAndSeparateVat()
    {
        var invoice = Invoice();
        var draft = AccountingSuiteInvoice.Draft(invoice);
        Assert.NotNull(draft);
        var json = JsonSerializer.SerializeToElement(draft, SpecImport.Json);
        var header = json.GetProperty("header");
        var line = json.GetProperty("lines")[0].GetProperty("values");

        Assert.Equal(invoice.Id.ToString("N"), header.GetProperty("RefNum").GetString());
        Assert.True(header.GetProperty("DiscountLineItems").GetBoolean());
        Assert.False(header.TryGetProperty("DiscountPercent", out _));
        Assert.Equal("Percent", line.GetProperty("DiscountType").GetString());
        Assert.Equal(5m, line.GetProperty("DiscountPercent").GetDecimal());
        Assert.Equal(5m, line.GetProperty("Discount").GetDecimal());
        Assert.Equal(95m, line.GetProperty("LineTotal").GetDecimal());
        Assert.Equal(11.40m, header.GetProperty("VATTotal").GetDecimal());
        Assert.Equal(106.40m, header.GetProperty("DocumentTotal").GetDecimal());
    }

    [Theory]
    [InlineData("CreditMemo")]
    [InlineData("SalesOrder")]
    public void UnsupportedDocumentTypesHaveNoProviderDraft(string type)
    {
        var invoice = Invoice();
        invoice.Type = type;
        Assert.Null(AccountingSuiteInvoice.Draft(invoice));
    }

    [Fact]
    public void UnverifiedTaxAndDiscountTreatmentsHaveNoProviderDraft()
    {
        var invoice = Invoice();
        invoice.IncomeWithholding = 1;
        Assert.Null(AccountingSuiteInvoice.Draft(invoice));
        invoice = Invoice();
        invoice.Lines[0].CommercialDiscount = 4;
        Assert.Null(AccountingSuiteInvoice.Draft(invoice));
        invoice = Invoice();
        invoice.Lines[0].Terms = ConnectorRules.Freeze(new { classification = "VATable", inclusive = true });
        Assert.Null(AccountingSuiteInvoice.Draft(invoice));
    }

    [Fact]
    public async Task BothDevelopmentRoutesRequireAuthentication()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host.UseEnvironment("Development"));
        using var client = factory.CreateClient();
        var path = $"/api/workspace/{Guid.NewGuid()}/companies/{Guid.NewGuid()}/connect/accountingsuite";
        using var contract = await client.GetAsync(path + "/contract");
        using var preview = await client.GetAsync(path + $"/sales-invoices/{Guid.NewGuid()}/preview");
        Assert.Equal(HttpStatusCode.Unauthorized, contract.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, preview.StatusCode);
    }

    private static FiscalDocument Invoice() => new()
    {
        Type = "SalesInvoice", ExchangeRate = 1, GrossSales = 100, CommercialDiscount = 5,
        VatableSales = 95, Vat = 11.40m, Total = 106.40m, AmountDue = 106.40m,
        Lines =
        [
            new FiscalDocumentLine
            {
                Position = 1, Description = "Synthetic service", Quantity = 1, UnitPrice = 100, BaseFactor = 1,
                Gross = 100, CommercialDiscount = 5, VatableSales = 95, Vat = 11.40m, Total = 106.40m,
                Terms = ConnectorRules.Freeze(new
                {
                    classification = "VATable", inclusive = false,
                    discounts = new[] { new { scope = "Line", rule = new { terms = new { category = "Commercial", method = "Percentage", amount = "5" } } } }
                })
            }
        ]
    };
}

public sealed partial class IdentityTenantTests
{
    [PostgresFact]
    public async Task AccountingSuitePreviewUsesOnlyTheCompanyCommittedInvoiceAndConsumesNoCredits()
    {
        using var owner = await BillingBuyer();
        var company = await PaidCompany(owner, "ACCTSUITE");
        var discount = await Add(owner, MasterPath(company.Subscriber, company.Company), "discount-groups", "FIVE",
            Discount("Percentage", "5", "Line"));
        var form = Input(company, "SalesInvoice");
        form = form with { Lines = [form.Lines![0] with { DiscountGroupIds = [discount] }] };
        var quote = await DocPreview(owner, company, "SalesInvoice", form);
        var record = await CommitDocument(owner, company, "SalesInvoice", form, quote);
        var id = record.GetProperty("id").GetGuid();
        var wallet = await Balance(owner, company.Subscriber);
        var path = ConnectPath(company) + "/accountingsuite";
        var contract = await Json(owner, path + "/contract");
        Assert.Equal("WindowsBridgeRequired", contract.GetProperty("transport").GetString());
        Assert.Equal(3, contract.GetProperty("modules").GetArrayLength());

        var previewPath = path + $"/sales-invoices/{id}/preview";
        var draft = await Json(owner, previewPath);
        Assert.Equal("DraftPreview", draft.GetProperty("status").GetString());
        Assert.Equal(106.40m, draft.GetProperty("providerValues").GetProperty("header").GetProperty("DocumentTotal").GetDecimal());
        var evidence = await Json(owner, draft.GetProperty("fiscalEvidencePath").GetString()!);
        Assert.True(evidence.GetProperty("integrityVerified").GetBoolean());
        Assert.Equal(wallet, await Balance(owner, company.Subscriber));

        var (otherSubscriber, _, email) = await SeedSubscriber();
        using var outsider = Browser();
        await Login(outsider, email, _password);
        var otherCompany = await CreateCompany(outsider, otherSubscriber, "OTHERACS");
        await Expect(outsider.GetAsync(previewPath), HttpStatusCode.NotFound);
        await Expect(outsider.GetAsync($"/api/workspace/{otherSubscriber}/companies/{otherCompany}/connect/accountingsuite/sales-invoices/{id}/preview"),
            HttpStatusCode.NotFound);
    }
}
