using System.Text.Json;

namespace Embm.EFiscal.Api.Modules.MasterData;

internal record RegulatoryRule(string Id, string Label, string Authority, string Source, DateOnly SupportedFrom,
    string Version, string VerificationStatus, string Restrictions, int? DiscountRate = null, string? DiscountCategory = null);

internal static class RegulatoryCatalog
{
    public const string Vat = "PH-NIRC-STANDARD-VAT";
    public const string Books = "PH-109R-BOOKS";
    public const string Export = "PH-EXPORT-GOODS";
    public const string NonVat = "PH-NONVAT-SELLER";
    public const string Senior = "PH-SC-MEDICINE";
    public const string Pwd = "PH-PWD-MEDICINE";
    public const string SoloParent = "PH-SOLO-PARENT";
    public const string AthleteCoach = "PH-ATHLETE-COACH";
    public const string MedalOfValor = "PH-MEDAL-OF-VALOR";
    public const int MedicineDiscountRate = 20;
    public static readonly RegulatoryRule[] Rules =
    [
        new(Vat, "Standard domestic VAT", "Bureau of Internal Revenue",
            "https://bir-cdn.bir.gov.ph/BIR/pdf/RR%203-2024%20%28final%29.pdf", new(2024, 4, 27), "NIRC-106-108/EOPT",
            "VerifiedScope", "Ordinary domestic sales by a VAT-registered seller, subject to the applicable NIRC exceptions."),
        new(Books, "Section 109(R) qualifying books", "Philippine Congress / Bureau of Internal Revenue",
            "https://bir-cdn.bir.gov.ph/local/pdf/RMC%20No.%2089-2021%20RA%2011534.pdf", new(2021, 4, 11), "RA-11534/109-R",
            "VerifiedScope", "Covered books and qualifying publications that are not primarily devoted to paid advertisements. Authorize the item category and attest applicability."),
        new(Export, "Direct export of goods", "Bureau of Internal Revenue",
            "https://bir-cdn.bir.gov.ph/BIR/pdf/RR%2010-2025.pdf", new(2025, 4, 1), "RR-10-2025/106-A-2-a-1",
            "VerifiedScope", "VAT-registered seller, actual shipment from the Philippines to a foreign country, acceptable foreign currency proceeds accounted for under BSP rules. Applies to the narrow direct export scenario."),
        new(NonVat, "Configured non-VAT seller", "Bureau of Internal Revenue",
            "https://bir-cdn.bir.gov.ph/BIR/pdf/RR%203-2024%20%28final%29.pdf", new(2024, 4, 27), "NIRC-105/116-EOPT",
            "VerifiedScope", "Reflects configured NonVAT seller status. Percentage tax and other taxes require separate review."),
        new(Senior, "Senior citizen qualifying medicine", "Philippine Congress / Bureau of Internal Revenue",
            "https://www.lawphil.net/statutes/repacts/ra2010/ra_9994_2010.html", new(2022, 5, 18), "RA-9994/RMC-71-2022",
            "VerifiedScope", "Qualifying medicine for exclusive personal use. Confirm individual eligibility and supporting evidence. Review competing promotions separately.", MedicineDiscountRate, "SeniorCitizen"),
        new(Pwd, "PWD qualifying medicine", "Philippine Congress / Bureau of Internal Revenue",
            "https://lawphil.net/statutes/repacts/ra2016/ra_10754_2016.html", new(2022, 5, 18), "RA-10754/RMC-71-2022",
            "VerifiedScope", "Qualifying medicine for exclusive personal use. Confirm individual eligibility and supporting evidence. One statutory concession applies.", MedicineDiscountRate, "PWD"),
        new("PH-SC-PWD-BNPC", "Senior citizen or PWD basic necessities and prime commodities", "DTI / DA / DOE",
            "https://ncda.gov.ph/2024-revised-rules-on-granting-special-discounts-to-senior-citizens-and-persons-with-disability-on-purchase-of-basic-necessities-and-prime-commodities-joint-administrative-order-no-24-02-series-of-2/",
            new(2024, 3, 21), "JAO-24-02", "ReferenceOnly",
            "Covered goods retain applicable VAT. Purchase-booklet checks, weekly purchase limits, and competing promotions require a separate workflow.", 5),
        new(SoloParent, "Solo parent", "Philippine Congress / Bureau of Internal Revenue",
            "https://www.ntrc.gov.ph/images/BIR/RR/2023/RR%20No.%201-2023.pdf", new(2023, 1, 1), "RR-1-2023", "VerifiedScope",
            "Qualifying purchases are VAT-exempt. Covered goods, child age, income, identification, and booklet checks require a separate workflow.", 10, "SoloParent"),
        new(AthleteCoach, "National athlete or coach", "Philippine Congress",
            "https://www.lawphil.net/statutes/repacts/ra2015/ra_10699_2015.html", new(2020, 6, 13), "RA-10699/RR-13-2020", "VerifiedScope",
            "Confirm PNSTM ID and booklet, covered goods or services and actual exclusive use. Apply 20% to the VAT-exclusive price and retain applicable VAT on the price before this discount.", 20, "AthleteCoach"),
        new(MedalOfValor, "Medal of Valor awardee or qualified dependent", "Philippine Congress",
            "https://www.lawphil.net/statutes/repacts/ra2001/ra_9049_2001.html", new(2024, 4, 27), "RA-9049/RR-7-2024", "VerifiedScope",
            "Verify awardee or beneficiary status and covered goods or services. Apply 20% to the VAT-exclusive price and retain applicable VAT on the price before the discount.", 20, "MedalOfValor"),
        new("PH-WITHHOLDING", "Philippine withholding reference", "Bureau of Internal Revenue",
            "https://bir-cdn.bir.gov.ph/BIR/pdf/RR%20No.%2024-2025.pdf", new(2025, 11, 1), "RR-24-2025", "ReferenceOnly",
            "Payer, payment type, threshold, rate and base require a separately verified scenario.")
    ];

    public static RegulatoryRule? Find(string? id) => Rules.SingleOrDefault(x => x.Id == id);

    public static string Status(string kind, JsonElement data)
    {
        if (kind == "discount-groups" && data.Str("category") == "Commercial") return "Commercial";
        if (kind == "ewt-codes") return "BuyerConfirmationRequired";
        var source = Find(data.Str("authority"));
        if (source is not { VerificationStatus: "VerifiedScope" }) return "Unverified";
        if (!Supports(kind, data, source.Id)) return "ConfigurationRequiresReview";
        return data.Flag("companyAuthorized") ? "AuthorizedForPreview" : "CompanyAuthorizationRequired";
    }

    public static bool Supports(string kind, JsonElement data, string source)
    {
        if (kind == "tax-groups")
        {
            var classification = data.Str("classification");
            var components = data.Array("components");
            if (components.Any(x => x.Str("kind") != "VAT")) return false;
            return source switch
            {
                Vat => classification == "VATable" && components.Length == 1 && components[0].Num("rate") == 12m && components[0].Str("basis") == "NetSales",
                Books => classification == "VATExempt" && data.Ref("category").HasValue,
                Export => classification == "ZeroRated" && data.Ref("category").HasValue,
                NonVat => classification == "NonVAT",
                _ => false
            };
        }
        var rule = Find(source);
        return kind == "discount-groups" && rule is { DiscountCategory: not null, DiscountRate: not null }
            && data.Str("category") == rule.DiscountCategory && data.Num("amount") == rule.DiscountRate
            && data.Str("method") == "Percentage"
            && data.Str("taxTreatment") == (source is Senior or Pwd or SoloParent ? "VATExempt" : "ReduceBase")
            && data.Str("combination") == "Exclusive" && data.Str("scope") == "Line" && !data.TryGetProperty("maximum", out _)
            && (data.Ref("item").HasValue || data.Ref("itemCategory").HasValue);
    }
}

