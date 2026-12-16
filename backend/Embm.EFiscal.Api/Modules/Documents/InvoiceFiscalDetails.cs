using System.Text.Json.Serialization;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.MasterData;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.MasterData.MasterRegistry;

namespace Embm.EFiscal.Api.Modules.Documents;

internal record CwtInput(string? Choice, bool BuyerConfirmed, string? Atc, string? Classification,
    string? Rate, string? TaxBase, string? Reference,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool UseSelectedLines = false);
internal record CwtChoice(string Id, string Label, decimal? Rate,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Company = false, string? Atc = null, string? Classification = null);
internal record CwtSnapshot(string Choice, int DefaultsRevision, bool BuyerConfirmed, string Atc, string Classification,
    decimal Rate, decimal TaxBase, decimal Amount, string Reference, decimal InvoiceTotal, decimal AmountDue,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? CompanyRuleRevision = null, Guid? AccountId = null);
internal record FixedWithholdingLine(int Position, decimal? WhtRate, decimal WhtBase, decimal WhtAmount, decimal CreditableVatBase, decimal CreditableVatAmount);
internal record FixedWithholdingSnapshot(bool CreditableVatWithholding, FixedWithholdingLine[] Lines);
internal record SignaturePoint(int X, int Y);
internal record StatutoryIdentity(string? Category, string? IdNumber, SignaturePoint[][]? Signature);

internal static class InvoiceFiscalDetails
{
    private static IEnumerable<CwtChoice> PublishedChoices(FiscalDefaultsVersion defaults) =>
        FiscalDefaults.PublishedChoices(defaults)
            .Where(x => (x.Id is "wht-goods" or "wht-services") ||
                (x.Group == "WHT" && x.Classification == "CreditableWithholding" && x.Treatment == "NetSales"))
            .Select(x => new CwtChoice(x.Id, x.Label, x.Id switch { "wht-goods" => 1m, "wht-services" => 2m, _ => x.Rate }))
            .Append(new("buyer-confirmed", "Other buyer-confirmed CWT", null));

    private static IQueryable<MasterRevision> CompanyRules(EfiscalDbContext db, Guid subscriber, Guid company, DateOnly date, Guid? id = null)
    {
        var groups = db.MasterRecords.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company && (x.Kind == "tax-groups" || x.Kind == "ewt-codes"));
        if (id is { } selected) groups = groups.Where(x => x.Id == selected);
        return from taxGroup in groups
               from revision in db.MasterRevisions.AsNoTracking()
                   .Where(x => x.SubscriberId == subscriber && x.CompanyId == company && x.RecordId == taxGroup.Id && x.EffectiveFrom <= date)
                   .OrderByDescending(x => x.EffectiveFrom).ThenByDescending(x => x.Revision).Take(1)
               where revision.Active && (revision.EffectiveThrough == null || revision.EffectiveThrough >= date)
               orderby taxGroup.Code
               select revision;
    }

    private static CwtChoice? CompanyChoice(MasterRevision? rule)
    {
        if (rule?.Data.Str("atc") is { } atc && rule.Data.Str("description") is { } description &&
            decimal.TryParse(rule.Data.Str("percentage"), System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out var percentage))
            return new(rule.RecordId.ToString(), rule.Name, percentage, Company: true, atc, description);
        if (rule is null || rule.Data.Str("classification") != "Other" || rule.Data.Str("treatment") != "Exclusive" ||
            rule.Data.Ref("category") is not null || rule.Data.Ref("customerGroup") is not null) return null;
        var parts = rule.Data.Array("components");
        if (parts.Length != 1 || parts[0].Str("kind") != "CreditableWithholding" || parts[0].Str("basis") != "NetSales") return null;
        var rate = parts[0].Num("rate");
        return rate > 0 ? new(rule.RecordId.ToString(), rule.Name, rate, Company: true) : null;
    }

    public static async Task<CwtChoice[]> Choices(EfiscalDbContext db, Guid subscriber, Guid company, DateOnly date, CancellationToken ct)
    {
        var companyRules = await CompanyRules(db, subscriber, company, date).ToArrayAsync(ct);
        return PublishedChoices(await FiscalDefaults.Current(db, ct)).Concat(companyRules.Select(CompanyChoice).OfType<CwtChoice>()).ToArray();
    }

    internal static decimal[] CoveredSales(FiscalDocument doc, DocumentLineInput[] lines) =>
        doc.Lines.Zip(lines, (line, selection) => selection.ExcludeFromCwt ? 0m : line.Total - line.Vat).ToArray();

    public static async Task<CwtSnapshot> ApplyCwt(EfiscalDbContext db, FiscalDocument doc, CwtInput input, DocumentLineInput[] lines, DateOnly date, CancellationToken ct)
    {
        var defaults = await FiscalDefaults.Current(db, ct);
        var companyRule = Guid.TryParse(input.Choice, out var id)
            ? await CompanyRules(db, doc.SubscriberId, doc.CompanyId, date, id).SingleOrDefaultAsync(ct) : null;
        var choice = CompanyChoice(companyRule) ?? PublishedChoices(defaults).SingleOrDefault(x => x.Id == input.Choice);
        Need(choice is not null, "cwt", "Choose a published or company CWT option, or enter buyer-confirmed CWT.");
        Need(input.BuyerConfirmed, "cwt", "Use withholding information communicated by the buyer.");
        if (input.UseSelectedLines)
        {
            Need(choice!.Company && choice.Atc is not null && ValidText(choice.Classification, 120) && choice.Rate is > 0,
                "cwt", "Select a configured EWT code with an ATC, classification and rate.");
            Need(string.IsNullOrWhiteSpace(input.Reference) || ValidText(input.Reference, 120), "cwt", "Enter a valid supporting reference if supplied.");
        }
        else
            Need(ValidText(input.Reference, 120), "cwt", "Enter the supporting reference.");
        var atc = input.Atc?.Trim().ToUpperInvariant();
        Need(atc is { Length: >= 3 and <= 12 } && atc.All(char.IsAsciiLetterOrDigit) && ValidText(input.Classification, 120),
            "cwt", "Enter the ATC and income-payment classification supplied by the buyer.");
        if (choice!.Atc is not null)
            Need(choice.Atc.Equals(atc, StringComparison.OrdinalIgnoreCase) &&
                choice.Classification == input.Classification?.Trim(), "cwt", "Use the selected EWT code’s ATC and income-payment description.");
        var account = companyRule?.Data.Ref("account");
        if (account.HasValue)
            Need(await db.MasterRecords.AnyAsync(x => x.SubscriberId == doc.SubscriberId && x.CompanyId == doc.CompanyId &&
                x.Id == account && x.Kind == "accounts" && x.Active, ct), "cwt", "Select an EWT code with an active account.");
        Need(doc.Currency == "PHP", "cwt", "Enter buyer-confirmed CWT on a PHP invoice.");
        Need(doc.IncomeWithholding == 0, "cwt", "Use one creditable withholding calculation per invoice.");
        Need(MasterSchema.DecimalText(input.Rate, out var rate) && rate > 0 && rate <= 100 &&
            decimal.Round(rate, 4) == rate && (choice!.Rate is null || rate == choice.Rate), "cwt", "Enter the applicable CWT rate for this choice.");
        var bases = CoveredSales(doc, lines);
        decimal basis;
        if (input.UseSelectedLines)
        {
            Need(string.IsNullOrWhiteSpace(input.TaxBase), "cwt", "The selected lines determine the tax base.");
            basis = bases.Sum();
        }
        else
            Need(MasterSchema.DecimalText(input.TaxBase, out basis), "cwt", "Enter the buyer-confirmed tax base.");
        Need(basis > 0 && FinancialMath.Round(basis, doc.Precision) == basis && basis <= bases.Sum(),
            "cwt", "Withholding requires a positive tax base up to the covered lines’ sales net of VAT.");
        var amount = FinancialMath.Round(basis * rate / 100m, doc.Precision);
        Need(amount > 0, "cwt", "The entered base and rate round to zero withholding.");
        var allocation = FinancialMath.Allocate(amount, bases, doc.Precision);
        for (var i = 0; i < allocation.Length; i++) doc.Lines[i].IncomeWithholding += allocation[i];
        return new(choice!.Id, defaults.Revision, true, atc!, input.Classification!.Trim(), rate, basis, amount,
            input.Reference?.Trim() ?? "", doc.Total, doc.AmountDue - amount, companyRule?.Revision, account);
    }

    public static FixedWithholdingSnapshot ApplyFixedWithholding(FiscalDocument doc, DocumentLineInput[] inputs, bool creditableVatWithholding)
    {
        Need(doc.Currency == "PHP", "withholding", "Use withholding on PHP transactions.");
        Need(inputs.Length == doc.Lines.Count, "withholding", "Withholding selections must match the transaction lines.");
        Need(!inputs.Any(x => x.WhtRate.HasValue) || doc.IncomeWithholding == 0m, "withholding",
            "Line WHT cannot be combined with an existing income withholding calculation.");
        Need(!creditableVatWithholding || doc.VatWithholding == 0m && doc.VatableSales > 0m, "withholding",
            "CWHT (5%) requires VATable sales without an existing VAT withholding calculation.");
        var results = new List<FixedWithholdingLine>();
        for (var i = 0; i < inputs.Length; i++)
        {
            var line = doc.Lines[i];
            var rate = inputs[i].WhtRate;
            Need(rate is null or 0.5m or 1m or 2m or 5m or 10m or 15m, $"lines[{i}].whtRate",
                "Choose one of the fixed WHT rates: 0.5%, 1%, 2%, 5%, 10% or 15%.");
            var whtBase = rate.HasValue ? line.Total - line.Vat : 0m;
            var vatBase = creditableVatWithholding ? line.VatableSales : 0m;
            var wht = FinancialMath.Round(whtBase * (rate ?? 0m) / 100m, doc.Precision);
            var vat = FinancialMath.Round(vatBase * 0.05m, doc.Precision);
            Need(line.IncomeWithholding + line.VatWithholding + wht + vat <= line.Total,
                $"lines[{i}].withholding", "Withholding exceeds the line total.");
            line.IncomeWithholding += wht;
            line.VatWithholding += vat;
            if (rate.HasValue || creditableVatWithholding && vatBase > 0m)
                results.Add(new(line.Position, rate, whtBase, wht, vatBase, vat));
        }
        return new(creditableVatWithholding, results.ToArray());
    }

    public static DocumentInput AttestStatutoryId(DocumentInput input, string type, bool canAuthorizeDiscount)
    {
        if (input.AttestedStatutoryIdNumber is not { } id) return input;
        Need(type is "SalesOrder" or "SalesInvoice", "statutoryIdentity", "Use the buyer ID on a Sales Order or Sales Invoice.");
        Need(canAuthorizeDiscount, "statutoryIdentity", "A user with Manage Discount Groups permission must authorize this discount.");
        Need(ValidText(id, 80), "statutoryIdentity", "Enter the buyer’s statutory or government-issued ID number.");
        id = id.Trim();
        var categories = input.Lines!.Select(line => (line.DiscountGroupIds ?? [])
            .Select(FiscalDefaults.StatutoryCategory).OfType<string>().Distinct().ToArray()).ToArray();
        var selected = categories.SelectMany(x => x).Distinct().ToArray();
        Need(selected.Length == 1, "statutoryIdentity", "Use one supported statutory discount category per transaction.");
        var identity = input.StatutoryIdentity;
        Need(identity is null || identity.Category == selected[0] && identity.IdNumber?.Trim() == id,
            "statutoryIdentity", "Use the same buyer ID and category for the discount and signature.");
        return input with
        {
            StatutoryIdentity = new(selected[0], id, identity?.Signature),
            Lines = input.Lines!.Select((line, index) => categories[index].Length == 0 ? line : line with
            {
                // Submitting the ID with this flow attests eligibility and supporting documents for the full line.
                Eligibility = new(categories[index][0], null, true, true, true, true, false, true, line.ItemId)
            }).ToArray()
        };
    }

    public static StatutoryIdentity? Statutory(FiscalDocument doc, DocumentInput input, bool committing)
    {
        var categories = doc.Lines
            .Where(line => line.StatutoryDiscount > 0)
            .Select(line => input.Lines![line.Position - 1].Eligibility?.Category)
            .Distinct().ToArray();
        if (categories.Length == 0)
        {
            Need(input.StatutoryIdentity is null, "statutoryIdentity", "Apply an eligible statutory discount before entering buyer ID and signature.");
            return null;
        }
        var identity = input.StatutoryIdentity;
        Need(categories.Length == 1 && identity is not null && categories[0] == identity.Category,
            "statutoryIdentity", "Select the same statutory category for the buyer ID and the discounted lines.");
        Need(ValidText(identity!.IdNumber, 80), "statutoryIdentity", "Enter the buyer's statutory or government-issued ID number.");
        var signature = identity.Signature;
        var signatureRequired = doc.Type == "SalesInvoice" && (committing || input.AttestedStatutoryIdNumber is null);
        Need(!signatureRequired && signature is null or { Length: 0 } ||
            signature is { Length: > 0 and <= 24 } && signature.All(stroke => stroke is { Length: >= 2 and <= 1_200 } &&
            stroke.All(point => point is { X: >= 0 and <= 1000, Y: >= 0 and <= 300 })) &&
            signature.Sum(stroke => stroke.Length) <= 1_200 &&
            signature.Any(stroke => stroke.Any(point => point != stroke[0])),
            "statutoryIdentity", "Capture a handwritten buyer signature.");
        return identity with { IdNumber = identity.IdNumber!.Trim() };
    }

    private static bool ValidText(string? value, int max) =>
        ApiSupport.Text(value, max) && value!.All(c => !char.IsControl(c));
}
