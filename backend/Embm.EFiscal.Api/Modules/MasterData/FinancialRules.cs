using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.MasterData.MasterRegistry;

namespace Embm.EFiscal.Api.Modules.MasterData;

internal record ResolvedRule(MasterRecord Record, MasterRevision Revision)
{
    public JsonElement Data => Revision.Data;
    public RuleSnapshot Snapshot() => new(Record.Id, Record.Code, Revision.Name, Revision.Revision, Revision.EffectiveFrom,
        Data.Str("authority"), MasterRegistry.SafeData(Data));
}

internal sealed class EffectiveRules(EfiscalDbContext db, IQueryable<MasterRecord> scope, DateOnly date)
{
    private readonly Dictionary<Guid, ResolvedRule> cache = [];
    private Dictionary<Guid, FiscalChoice>? publishedLineDiscounts;
    private FiscalDefaultsVersion? publishedDefaults;

    public async Task<ResolvedRule> Find(Guid id, string kind, string field, CancellationToken ct)
    {
        if (!cache.TryGetValue(id, out var match))
        {
            // Select by date before evaluating activity or end date, so an expired revision does not revive an earlier rule.
            var record = await scope.SingleOrDefaultAsync(x => x.Id == id && x.Kind == kind, ct);
            Need(record is not null, field, "Choose a rule from this company.");
            var revision = await MasterRegistry.EffectiveRevision(db, record!, date, ct);
            Need(revision is not null,
                field, $"No active version of {record!.Code} applies on the selected date.");
            match = new(record!, revision!);
            cache[id] = match;
        }
        Need(match.Record.Kind == kind, field, "Choose a rule of the applicable type.");
        return match;
    }

    public async Task<ResolvedRule[]> Discounts(Guid[] ids, CancellationToken ct, bool allowPublished = false, Guid? authorizedItem = null)
    {
        Need(ids.Length <= 20 && ids.Length == ids.Distinct().Count(), "discounts", "Select up to 20 distinct discounts.");
        var list = new List<ResolvedRule>();
        if (allowPublished && ids.Length > 0 && publishedLineDiscounts is null)
        {
            var current = await FiscalDefaults.Current(db, ct);
            publishedDefaults = current;
            publishedLineDiscounts = FiscalDefaults.PublishedChoices(current)
                .Select(choice => (Choice: choice, Id: FiscalDefaults.LineDiscountId(choice)))
                .Where(x => x.Id.HasValue).ToDictionary(x => x.Id!.Value, x => x.Choice);
        }
        foreach (var id in ids)
            list.Add(allowPublished && publishedLineDiscounts?.TryGetValue(id, out var preset) == true
                ? FiscalDefaults.LineDiscount(publishedDefaults!, preset, id, authorizedItem) : await Find(id, "discount-groups", "discounts", ct));
        return list.OrderBy(x => x.Data.Num("priority")).ThenBy(x => x.Record.Code).ToArray();
    }
}

internal static class FinancialRules
{
    // Stable system identifiers are part of the immutable financial snapshot, not tenant master records.
    public static TaxTreatment BuiltInVat(string code, string seller, DateOnly date, string itemType,
        EligibilityProof? eligibility, string? vatBasis, bool requireVatBasis = true)
    {
        var (id, classification, name, rate) = code switch
        {
            "VAT" => (new Guid("20d5e28a-cc18-4ea8-820d-7a2300000001"), "VATable", "VAT", 12m),
            "ZRT" => (new Guid("20d5e28a-cc18-4ea8-820d-7a2300000002"), "ZeroRated", "Zero-rated", 0m),
            "EXT" => (new Guid("20d5e28a-cc18-4ea8-820d-7a2300000003"), "VATExempt", "VAT-exempt", 0m),
            "NVT" => (new Guid("20d5e28a-cc18-4ea8-820d-7a2300000004"), "NonVAT", "Non-VAT", 0m),
            _ => throw new MasterValidation("vatCode", "Choose 12%, ZRT, EXT or NVT.")
        };
        Need(seller is "VAT" or "NonVAT", "vatCode", "Configure the seller's VAT registration status.");
        Need(code is not ("VAT" or "ZRT") || seller == "VAT", "vatCode",
            $"{code} requires a VAT-registered seller.");
        Need(code != "NVT" || seller == "NonVAT", "vatCode", "NVT requires a non-VAT-registered seller.");
        var basis = vatBasis?.Trim();
        Need(basis is null || basis.Length <= 600 && !basis.Any(char.IsControl), "vatBasis",
            "Enter a VAT basis of up to 600 characters.");
        string? authority = code == "VAT" ? RegulatoryCatalog.Vat : code == "NVT" ? RegulatoryCatalog.NonVat : null;
        if (code == "ZRT" && eligibility?.Category == "DirectExport")
        {
            Need(itemType == "Goods" && eligibility is { ItemCovered: true, SupportingEvidenceChecked: true } &&
                date >= RegulatoryCatalog.Find(RegulatoryCatalog.Export)!.SupportedFrom, "vatCode",
                "ZRT direct export requires qualifying exported goods and supporting evidence.");
            authority = RegulatoryCatalog.Export;
        }
        else if (code == "EXT" && eligibility?.Category == "CoveredPublication")
        {
            Need(eligibility is { ItemCovered: true, SupportingEvidenceChecked: true } &&
                date >= RegulatoryCatalog.Find(RegulatoryCatalog.Books)!.SupportedFrom, "vatCode",
                "EXT publication requires qualifying publications and supporting evidence.");
            authority = RegulatoryCatalog.Books;
        }
        else if (requireVatBasis && code is ("ZRT" or "EXT"))
            Need(!string.IsNullOrWhiteSpace(basis), "vatBasis",
                $"Enter the applicable legal or documentary basis for {code} before issuing the invoice.");
        // General ZRT/EXT selections are recorded as accountant-supplied classifications,
        // not as a platform verification or a government authorization.
        var components = code == "VAT" ? new[] { new TaxComponent("VAT", "NetSales", rate) } : Array.Empty<TaxComponent>();
        var snapshot = new RuleSnapshot(id, code, name, 1, null, authority, new
        {
            builtIn = true, classification, rate, components, vatBasis = basis,
            eligibility = code is "ZRT" or "EXT" ? eligibility : null,
            classificationSource = code is "ZRT" or "EXT" ? "UserDeclared" : "SellerRegistration"
        });
        return new(classification, false, MidpointRounding.AwayFromZero, components, snapshot);
    }

    public static TaxTreatment Tax(ResolvedRule selected, MasterRecord item, MasterRecord? group, EligibilityProof? eligibility, DateOnly date, string seller)
    {
        var rule = selected.Data;
        var classification = rule.Str("classification")!;
        var authority = RegulatoryCatalog.Find(rule.Str("authority"));
        Need(authority is { VerificationStatus: "VerifiedScope" } && rule.Flag("companyAuthorized") && date >= authority.SupportedFrom &&
            RegulatoryCatalog.Supports("tax-groups", rule, authority.Id), "taxGroup",
            "Select a company-authorized, verified tax rule that matches this classification and date.");
        var components = rule.Array("components").Select(x => new TaxComponent(x.Str("kind")!, x.Str("basis")!, x.Num("rate"))).ToArray();
        Need(classification is not ("VATable" or "ZeroRated") || seller == "VAT", "taxGroup", "This treatment requires a configured VAT-registered seller.");
        Need(classification != "NonVAT" || seller == "NonVAT", "taxGroup", "This treatment requires a configured non-VAT seller.");
        Need(Matches(rule.Ref("category"), item.Data.Ref("category")) && Matches(rule.Ref("customerGroup"), group?.Id),
            "taxGroup", "This tax group does not apply to the selected item or customer group.");
        if (authority!.Id == RegulatoryCatalog.Books)
            Need(rule.Ref("category").HasValue && eligibility is { Category: "CoveredPublication", ItemCovered: true, SupportingEvidenceChecked: true },
                "eligibility", "Verify this publication satisfies Section 109(R) and use its authorized item category.");
        if (authority.Id == RegulatoryCatalog.Export)
            Need(rule.Ref("category").HasValue && item.Data.Str("itemType") == "Goods" &&
                eligibility is { Category: "DirectExport", ItemCovered: true, SupportingEvidenceChecked: true },
                "eligibility", "Confirm the goods, actual export and qualifying accounted proceeds using supporting documents.");
        return new(classification, rule.Str("treatment") == "Inclusive", rule.Str("rounding") == "HalfEven"
            ? MidpointRounding.ToEven : MidpointRounding.AwayFromZero, components, selected.Snapshot());
    }

    public static void ApplyLine(CalculationLine line, ResolvedRule selected, EligibilityProof? proof, MasterRecord? customer,
        MasterRecord? group, DateOnly date, int precision)
    {
        var rule = selected.Data;
        Need(rule.Str("scope") == "Line", "discounts", "Use document discounts at document level.");
        Need(Matches(rule.Ref("item"), line.Item.Id), "discounts", $"Discount {selected.Record.Code} does not apply to this item.");
        Need(Matches(rule.Ref("itemCategory"), line.Item.Data.Ref("category")), "discounts", $"Discount {selected.Record.Code} does not apply to this item's category.");
        Need(Matches(rule.Ref("customer"), customer?.Id), "discounts", $"Discount {selected.Record.Code} does not apply to this customer.");
        Need(Matches(rule.Ref("customerGroup"), group?.Id), "discounts", $"Discount {selected.Record.Code} does not apply to this customer's group.");
        Need(line.Quantity >= rule.Num("minimumQuantity"), "discounts", $"Discount {selected.Record.Code} requires a minimum quantity of {rule.Num("minimumQuantity")}.");
        CanCombine(line, rule, "discounts");
        if (rule.Str("category") != "Commercial")
        {
            Statutory(line, selected, proof, customer, date, precision);
            return;
        }
        var amount = Discount(rule, line.Remaining, precision, line.Tax.Rounding);
        line.Discounts.Add(new(selected.Snapshot(), rule.Str("combination")!, amount, line.Remaining, "Line"));
        line.Remaining -= amount;
    }

    public static void ApplyManualLine(CalculationLine line, ManualLineDiscount discount, int precision)
    {
        Need(discount.Method is "Percentage" or "Fixed", "manualDiscount", "Choose a percentage or fixed discount amount.");
        Need(MasterSchema.DecimalText(discount.Value, out var value) && value >= 0 &&
            (discount.Method == "Percentage" ? value <= 100 : value <= line.Remaining), "manualDiscount",
            discount.Method == "Percentage" ? "Enter a discount from 0% to 100%." : "Enter a discount between zero and the line amount.");
        var amount = FinancialMath.Discount(line.Remaining, value, discount.Method!, null, precision, line.Tax.Rounding);
        var snapshot = new RuleSnapshot(Guid.Empty, "REGULAR", "Regular Discount", 1, null, null,
            new { method = discount.Method, amount = MasterSchema.Money(value) });
        line.Discounts.Add(new(snapshot, "Stackable", amount, line.Remaining, "Line"));
        line.Remaining -= amount;
    }

    public static void ApplyDocument(IReadOnlyList<CalculationLine> lines, ResolvedRule selected, MasterRecord? customer, MasterRecord? group, int precision)
    {
        var rule = selected.Data;
        Need(rule.Str("scope") == "Document" && rule.Str("category") == "Commercial", "documentDiscounts",
            "Select a commercial discount configured at document level.");
        var eligible = lines.Where(line => Applies(rule, line, customer, group)).ToArray();
        Need(eligible.Length > 0, "documentDiscounts", "No lines meet this document discount's conditions.");
        foreach (var line in eligible) CanCombine(line, rule, "documentDiscounts");
        var bases = eligible.Select(line => line.Remaining).ToArray();
        var amount = Discount(rule, bases.Sum(), precision, MidpointRounding.AwayFromZero);
        var allocated = FinancialMath.Allocate(amount, bases, precision);
        for (var index = 0; index < eligible.Length; index++)
        {
            eligible[index].Discounts.Add(new(selected.Snapshot(), rule.Str("combination")!, allocated[index], bases[index], "Document"));
            eligible[index].Remaining -= allocated[index];
        }
    }

    private static void Statutory(CalculationLine line, ResolvedRule selected, EligibilityProof? proof,
        MasterRecord? customer, DateOnly date, int precision)
    {
        var rule = selected.Data;
        var authority = RegulatoryCatalog.Find(rule.Str("authority"));
        var category = rule.Str("category");
        var discountCode = selected.Record.Code;
        Need(authority is { VerificationStatus: "VerifiedScope" } && rule.Flag("companyAuthorized"),
            "discounts", $"Discount {discountCode} is not authorized for use. Review its configuration in Discount groups.");
        Need(date >= authority!.SupportedFrom, "discounts", $"Discount {discountCode} is not effective on the invoice date.");
        Need(RegulatoryCatalog.Supports("discount-groups", rule, authority.Id), "discounts",
            $"Discount {discountCode} has an unsupported rate or tax treatment. Review its configuration in Discount groups.");
        Need(authority.Id is not (RegulatoryCatalog.Senior or RegulatoryCatalog.Pwd or RegulatoryCatalog.SoloParent) ||
            line.Item.Data.Str("itemType") == "Goods", "discounts", $"Discount {discountCode} applies to eligible goods, not services.");
        Need(authority.Id != RegulatoryCatalog.MedalOfValor || line.Tax.Classification is "VATable" or "NonVAT",
            "discounts", $"Discount {discountCode} requires a VATable or Non-VAT tax treatment.");
        Need(customer?.Data.Str("classification") == "Individual", "eligibility",
            $"Discount {discountCode} requires an Individual customer. Check the customer classification in Master Data, or select a different discount.");
        Need(proof is not null && proof.Category == category, "eligibility",
            $"Discount {discountCode} requires matching statutory eligibility. Review the discount details under Line options.");
        Need(proof!.IdentityChecked, "eligibility", $"Verify the buyer's ID for discount {discountCode}.");
        Need(proof.ExclusiveUse, "eligibility", $"Confirm the purchase is for the eligible buyer's exclusive use for discount {discountCode}.");
        Need(proof.ItemCovered, "eligibility", $"Confirm that the item is covered by discount {discountCode}.");
        Need(proof.SupportingEvidenceChecked, "eligibility", $"Verify the supporting documents for discount {discountCode}.");
        Need(!proof.CompetingPromotion, "eligibility", $"Discount {discountCode} cannot be applied with the selected competing promotion.");
        Need(authority.Id is RegulatoryCatalog.Senior or RegulatoryCatalog.Pwd || proof.ProgramRequirementsChecked,
            "eligibility", $"Confirm the required program documents and eligibility conditions for discount {discountCode} under Line options.");
        var quantity = proof!.Quantity is null ? line.Quantity : Quantity(proof.Quantity);
        Need(quantity <= line.Quantity && quantity >= rule.Num("minimumQuantity"), "eligibility",
            "Use a qualifying quantity within the line quantity and configured eligibility.");
        var rounding = line.Tax.Rounding;
        var portion = FinancialMath.Round(line.Remaining * (quantity / line.Quantity), precision, rounding);
        var rate = line.Tax.Components.SingleOrDefault(x => x.Kind == "VAT")?.Rate ?? 0m;
        var eligibleBase = FinancialMath.Round(portion / (line.Tax.Inclusive ? 1m + rate / 100m : 1m), precision, rounding);
        if (line.Tax.Classification == "VATable" && rule.Str("taxTreatment") == "VATExempt")
        {
            line.StatutoryPortion = portion;
            line.StatutoryBase = eligibleBase;
        }
        var reduction = FinancialMath.Discount(eligibleBase, authority.DiscountRate!.Value, "Percentage", null, precision, rounding);
        line.Discounts.Add(new(selected.Snapshot(), "Exclusive", reduction, eligibleBase, "Statutory"));
    }

    private static void CanCombine(CalculationLine line, JsonElement rule, string field) =>
        Need(line.Discounts.Count == 0 || rule.Str("combination") == "Stackable" && line.Discounts.All(x => x.Combination == "Stackable"),
            field, "The selected discounts cannot be combined on a line.");
    private static decimal Discount(JsonElement rule, decimal basis, int precision, MidpointRounding rounding) =>
        FinancialMath.Discount(basis, rule.Num("amount"), rule.Str("method")!, OptionalAmount(rule, "maximum"), precision, rounding);
    private static bool Applies(JsonElement rule, CalculationLine line, MasterRecord? customer, MasterRecord? group) =>
        Matches(rule.Ref("item"), line.Item.Id) && Matches(rule.Ref("itemCategory"), line.Item.Data.Ref("category"))
        && Matches(rule.Ref("customer"), customer?.Id) && Matches(rule.Ref("customerGroup"), group?.Id)
        && line.Quantity >= rule.Num("minimumQuantity");
    private static bool Matches(Guid? condition, Guid? id) => condition is null || condition == id;
    private static decimal? OptionalAmount(JsonElement data, string key) => data.TryGetProperty(key, out _) ? data.Num(key) : null;

    public static decimal Quantity(string? value)
    {
        Need(MasterSchema.DecimalText(value, out var quantity) && quantity > 0 && quantity <= 1_000_000_000m,
            "quantity", "Enter a positive decimal quantity up to one billion.");
        return quantity;
    }
}

