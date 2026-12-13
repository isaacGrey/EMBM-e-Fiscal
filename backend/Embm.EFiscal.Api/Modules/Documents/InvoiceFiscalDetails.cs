using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.MasterData;
using static Embm.EFiscal.Api.Modules.MasterData.MasterRegistry;

namespace Embm.EFiscal.Api.Modules.Documents;

internal record CwtInput(string? Choice, bool BuyerConfirmed, string? Atc, string? Classification,
    string? Rate, string? TaxBase, string? Reference);
internal record CwtChoice(string Id, string Label, decimal? Rate);
internal record CwtSnapshot(string Choice, int DefaultsRevision, bool BuyerConfirmed, string Atc, string Classification,
    decimal Rate, decimal TaxBase, decimal Amount, string Reference, decimal InvoiceTotal, decimal AmountDue);
internal record SignaturePoint(int X, int Y);
internal record StatutoryIdentity(string? Category, string? IdNumber, SignaturePoint[][]? Signature);

internal static class InvoiceFiscalDetails
{
    public static IEnumerable<CwtChoice> Choices(FiscalDefaultsVersion defaults) =>
        FiscalDefaults.PublishedChoices(defaults)
            .Where(x => (x.Id is "wht-goods" or "wht-services") ||
                (x.Group == "WHT" && x.Classification == "CreditableWithholding" && x.Treatment == "NetSales"))
            .Select(x => new CwtChoice(x.Id, x.Label, x.Id switch { "wht-goods" => 1m, "wht-services" => 2m, _ => x.Rate }))
            .Append(new("buyer-confirmed", "Other buyer-confirmed CWT", null));

    public static CwtSnapshot ApplyCwt(FiscalDocument doc, CwtInput input, FiscalDefaultsVersion defaults)
    {
        var choice = Choices(defaults).SingleOrDefault(x => x.Id == input.Choice);
        Need(choice is not null, "cwt", "Choose a published CWT option or enter buyer-confirmed CWT.");
        Need(input.BuyerConfirmed && ValidText(input.Reference, 120),
            "cwt", "Confirm the buyer's withholding-agent status and enter the supporting reference.");
        var atc = input.Atc?.Trim().ToUpperInvariant();
        Need(atc is { Length: >= 3 and <= 12 } && atc.All(char.IsAsciiLetterOrDigit) && ValidText(input.Classification, 120),
            "cwt", "Enter the ATC and income-payment classification supplied by the buyer.");
        Need(doc.Currency == "PHP", "cwt", "Enter buyer-confirmed CWT on a PHP invoice.");
        Need(MasterSchema.DecimalText(input.Rate, out var rate) && rate > 0 && rate <= 100 &&
            decimal.Round(rate, 4) == rate && (choice!.Rate is null || rate == choice.Rate), "cwt", "Enter the applicable CWT rate for this choice.");
        var bases = doc.Lines.Select(line => line.Total - line.Vat).ToArray();
        Need(MasterSchema.DecimalText(input.TaxBase, out var basis) && basis > 0 &&
            FinancialMath.Round(basis, doc.Precision) == basis && basis <= bases.Sum(),
            "cwt", "Enter a positive buyer-confirmed tax base up to the invoice sales net of VAT.");
        var amount = FinancialMath.Round(basis * rate / 100m, doc.Precision);
        Need(amount > 0, "cwt", "The entered base and rate round to zero withholding.");
        var allocation = FinancialMath.Allocate(amount, bases, doc.Precision);
        for (var i = 0; i < allocation.Length; i++) doc.Lines[i].IncomeWithholding += allocation[i];
        return new(choice!.Id, defaults.Revision, true, atc!, input.Classification!.Trim(), rate, basis, amount,
            input.Reference!.Trim(), doc.Total, doc.AmountDue - amount);
    }

    public static StatutoryIdentity? Statutory(FiscalDocument doc, DocumentInput input)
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
        Need(signature is { Length: > 0 and <= 24 } && signature.All(stroke => stroke is { Length: >= 2 and <= 1_200 } &&
            stroke.All(point => point is { X: >= 0 and <= 1000, Y: >= 0 and <= 300 })) &&
            signature.Sum(stroke => stroke.Length) <= 1_200 &&
            signature.Any(stroke => stroke.Any(point => point != stroke[0])),
            "statutoryIdentity", "Capture a handwritten buyer signature.");
        return identity with { IdNumber = identity.IdNumber!.Trim() };
    }

    private static bool ValidText(string? value, int max) =>
        ApiSupport.Text(value, max) && value!.All(c => !char.IsControl(c));
}
