using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.CompanyConfiguration;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Embm.EFiscal.Api.Modules.MasterData;

internal sealed class FiscalDefaultsVersion
{
    public int Revision { get; set; }
    public string[] ChoiceIds { get; set; } = [];
    public string InvoicePaper { get; set; } = "A4";
    public int InvoiceVersion { get; set; } = 2;
    public string? InvoiceStyleJson { get; set; }
    public string? CustomChoicesJson { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public Guid? PublishedBy { get; set; }
}

internal record FiscalChoice(string Id, string Group, string Label, string? Note = null, string? Source = null,
    decimal? Rate = null, string? Classification = null, string? Treatment = null, string? Code = null);
internal record FiscalReferenceEdit(string Id, string Label, string? Note, decimal? Rate = null);
internal record FiscalCatalogEdits(FiscalChoice[] CustomChoices, FiscalReferenceEdit[] ReferenceEdits);
internal record FiscalDefaultsInput(int ExpectedRevision, string[]? ChoiceIds, string? InvoicePaper,
    InvoiceTemplateStyle? InvoiceStyle = null, FiscalChoice[]? CustomChoices = null, FiscalReferenceEdit[]? ReferenceEdits = null);

internal record InvoiceTemplateStyle(string Font = "sans", int FontSize = 10, string AccentColor = "#244769",
    int MarginMm = 18, string? Footer = null, string? DocumentNote = null, string? DocumentFooter = null,
    string DocumentNotePosition = "before-items", string DocumentFooterPosition = "after-permit")
{
    internal PdfLayout Layout(string paper, string? logo = null) => TemplateRules.Defaults("invoice").Layout with
    {
        PageSize = paper, Logo = logo, Font = Font, FontSize = FontSize, AccentColor = AccentColor, MarginMm = MarginMm, Footer = Footer,
        DocumentNote = DocumentNote, DocumentFooter = DocumentFooter,
        DocumentNotePosition = DocumentNotePosition, DocumentFooterPosition = DocumentFooterPosition
    };

    internal bool Valid(string paper) =>
        MarginMm is >= 12 and <= 24 && FontSize is >= 9 and <= 11 && TemplateRules.ValidLayout(Layout(paper));
}

internal static class FiscalDefaults
{
    public const string Manage = "FiscalDefaults.Manage";
    private static readonly string WithholdingSource = RegulatoryCatalog.Find("PH-WITHHOLDING")!.Source;
    public static readonly FiscalChoice[] Choices =
    [
        new("exclusive", "VAT", "Standard VAT 12% · VAT-exclusive prices"),
        new("inclusive", "VAT", "Standard VAT 12% · VAT-inclusive prices"),
        new("non-vat", "VAT", "Non-VAT seller"),
        new("wht-goods", "WHT", "Creditable withholding tax · 1% on qualifying purchases of goods",
            "Reference for qualifying payments by top withholding agents to local suppliers.", WithholdingSource),
        new("wht-services", "WHT", "Creditable withholding tax · 2% on qualifying purchases of services",
            "Reference for qualifying payments by top withholding agents to local suppliers.", WithholdingSource),
        DiscountChoice(RegulatoryCatalog.Senior, "SC", "Senior Citizen", "VATExempt"),
        DiscountChoice(RegulatoryCatalog.Pwd, "PWD", "Person with Disability", "VATExempt"),
        DiscountChoice(RegulatoryCatalog.AthleteCoach, "NAAC", "National Athletes and Coaches", "ReduceBase"),
        DiscountChoice(RegulatoryCatalog.MedalOfValor, "MOV", "Medal of Valor", "ReduceBase"),
        DiscountChoice(RegulatoryCatalog.SoloParent, "SP", "Solo Parent", "VATExempt")
    ];

    private static FiscalChoice DiscountChoice(string id, string code, string name, string treatment)
    {
        var rule = RegulatoryCatalog.Find(id)!;
        return new(id, "Discount", name, rule.Restrictions, rule.Source, rule.DiscountRate, Treatment: treatment, Code: code);
    }

    public static async Task<FiscalDefaultsVersion> Current(EfiscalDbContext db, CancellationToken ct) =>
        await db.Set<FiscalDefaultsVersion>().AsNoTracking().OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct)
        ?? new FiscalDefaultsVersion { ChoiceIds = Choices.Select(x => x.Id).ToArray() };

    public static bool ValidPaper(string? paper) => paper is "A4" or "Letter";

    internal static InvoiceTemplateStyle Style(FiscalDefaultsVersion row) => row.InvoiceStyleJson is null ? new()
        : JsonSerializer.Deserialize<InvoiceTemplateStyle>(row.InvoiceStyleJson, TemplateRules.Json)!;

    private static FiscalCatalogEdits Edits(FiscalDefaultsVersion row)
    {
        if (row.CustomChoicesJson is not { } json) return new([], []);
        using var document = JsonDocument.Parse(json);
        var edits = document.RootElement.ValueKind == JsonValueKind.Array
            ? new FiscalCatalogEdits(document.RootElement.Deserialize<FiscalChoice[]>(TemplateRules.Json)!, [])
            : document.RootElement.Deserialize<FiscalCatalogEdits>(TemplateRules.Json)!;
        return edits with { ReferenceEdits = edits.ReferenceEdits.Where(edit => Choices.Any(choice => choice.Id == edit.Id)).ToArray() };
    }

    private static IEnumerable<FiscalChoice> Catalog(FiscalCatalogEdits edits)
    {
        var references = edits.ReferenceEdits.ToDictionary(edit => edit.Id);
        return Choices.Select(choice => references.TryGetValue(choice.Id, out var edit)
            ? choice with { Label = edit.Label, Note = edit.Note, Rate = edit.Rate ?? choice.Rate } : choice)
            .Concat(edits.CustomChoices);
    }

    internal static IEnumerable<FiscalChoice> PublishedChoices(FiscalDefaultsVersion row) =>
        Catalog(Edits(row)).Where(x => row.ChoiceIds.Contains(x.Id));

    internal static Guid? LineDiscountId(FiscalChoice choice) =>
        choice.Group == "Discount" && (StatutoryPreset(choice) is not null ||
        choice.Rate is > 0 and <= 100 && choice is { Classification: "Commercial", Treatment: "Line" })
            ? DiscountId(choice.Id)
            : null;

    internal static RegulatoryRule? StatutoryPreset(FiscalChoice choice) =>
        choice.Id is RegulatoryCatalog.Senior or RegulatoryCatalog.Pwd or RegulatoryCatalog.SoloParent or RegulatoryCatalog.AthleteCoach or RegulatoryCatalog.MedalOfValor
            ? RegulatoryCatalog.Find(choice.Id) : null;

    private static Guid DiscountId(string id) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes("efiscal:published-line-discount:" + id)).AsSpan(0, 16));

    private static readonly Dictionary<Guid, string> StatutoryDiscountCategories = Choices
        .Where(choice => StatutoryPreset(choice) is not null)
        .ToDictionary(choice => DiscountId(choice.Id), choice => StatutoryPreset(choice)!.DiscountCategory!);

    internal static string? StatutoryCategory(Guid id) => StatutoryDiscountCategories.GetValueOrDefault(id);

    internal static ResolvedRule LineDiscount(FiscalDefaultsVersion row, FiscalChoice choice, Guid id, Guid? authorizedItem)
    {
        var statutory = StatutoryPreset(choice);
        return new(new MasterRecord { Id = id, Kind = "discount-groups", Code = choice.Code ?? choice.Id.ToUpperInvariant() },
            new MasterRevision { Revision = row.Revision, Name = choice.Label, Data = JsonSerializer.SerializeToElement(new
            {
                category = statutory?.DiscountCategory ?? "Commercial", scope = "Line", method = "Percentage",
                amount = statutory?.DiscountRate ?? choice.Rate!.Value, priority = 10, combination = "Exclusive",
                taxTreatment = statutory is null ? "ReduceBase" : choice.Treatment, authority = statutory?.Id,
                item = statutory is null ? null : authorizedItem, companyAuthorized = statutory is not null && authorizedItem.HasValue
            }) });
    }

    public static void MapFiscalDefaults(this WebApplication app)
    {
        var routes = app.MapGroup("/api/vendor/fiscal-defaults").RequireAuthorization("vendor")
            .WithTags("Platform fiscal defaults").AddEndpointFilter(ApiSupport.Protect);
        routes.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var db = http.RequestServices.GetRequiredService<EfiscalDbContext>();
            return await db.VendorConnectorGrants.AnyAsync(x => x.UserId == http.UserId() && x.Permission == Manage, http.RequestAborted)
                ? await next(context)
                : ApiSupport.Problem(403, "Fiscal defaults permission is required.");
        });
        routes.MapGet("/", async (EfiscalDbContext db, CancellationToken ct) => View(await Current(db, ct)));
        routes.MapPut("/", Publish);
        routes.MapPost("/invoice-preview", Documents.DocumentEndpoints.PreviewPlatformInvoice)
            .RequireRateLimiting("company-email-preview");
    }

    private static IResult View(FiscalDefaultsVersion row)
    {
        var edits = Edits(row);
        return Results.Ok(new { row.Revision, ChoiceIds = PublishedChoices(row).Select(choice => choice.Id).ToArray(), row.InvoicePaper, row.InvoiceVersion, row.PublishedAt, invoiceStyle = Style(row),
            choices = Catalog(edits), edits.CustomChoices, edits.ReferenceEdits, invoiceFields = TemplateRules.PdfFields });
    }

    private static async Task<IResult> Publish(FiscalDefaultsInput input, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (!ValidPaper(input.InvoicePaper)) return ApiSupport.Invalid("invoicePaper", "Choose A4 or Letter.");
        var current = await Current(db, ct);
        if (input.ExpectedRevision != current.Revision) return Conflict();
        var previousStyle = Style(current);
        var style = input.InvoiceStyle ?? previousStyle;
        if (!style.Valid(input.InvoicePaper!)) return ApiSupport.Invalid("invoiceStyle", "Check the appearance and use supported fields in invoice notes.");
        var previous = Edits(current);
        var custom = input.CustomChoices ?? previous.CustomChoices;
        if (custom.Length > 60 || custom.Any(x => !ValidChoice(x)) || custom.Select(x => x.Id).Distinct().Count() != custom.Length)
            return ApiSupport.Invalid("customChoices", "Provide unique classification codes, labels, valid rates, and applicable treatment.");
        var references = input.ReferenceEdits ?? previous.ReferenceEdits;
        if (references.Length > Choices.Length || references.Any(edit => edit is null || !Choices.Any(choice => choice.Id == edit.Id) ||
            !ApiSupport.Text(edit.Label, 100) || !ApiSupport.Optional(edit.Note, 240) ||
            edit.Rate is not null) ||
            references.Select(edit => edit.Id).Distinct().Count() != references.Length)
            return ApiSupport.Invalid("referenceEdits", "Edit preset labels and notes. Statutory rates are fixed.");
        var edits = new FiscalCatalogEdits(custom, references);
        var available = Catalog(edits).ToArray();
        var selected = input.ChoiceIds;
        if (selected is null || selected.Length > available.Length || selected.Distinct().Count() != selected.Length ||
            selected.Any(id => !available.Any(choice => choice.Id == id)))
            return ApiSupport.Invalid("choiceIds", "Choose unique entries from the available fiscal defaults.");
        var changedLayout = current.InvoicePaper != input.InvoicePaper || style != previousStyle;
        if (!changedLayout && current.ChoiceIds.ToHashSet().SetEquals(selected) &&
            previous.CustomChoices.SequenceEqual(custom) && previous.ReferenceEdits.SequenceEqual(references)) return View(current);
        var row = new FiscalDefaultsVersion
        {
            Revision = current.Revision + 1,
            ChoiceIds = available.Where(x => selected.Contains(x.Id)).Select(x => x.Id).ToArray(),
            InvoicePaper = input.InvoicePaper!,
            InvoiceVersion = current.InvoiceVersion + (changedLayout ? 1 : 0),
            InvoiceStyleJson = JsonSerializer.Serialize(style, TemplateRules.Json),
            CustomChoicesJson = JsonSerializer.Serialize(edits, TemplateRules.Json),
            PublishedAt = DateTimeOffset.UtcNow,
            PublishedBy = http.UserId()
        };
        db.Add(row);
        db.Audit("FiscalDefaults.Published", http.UserId());
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict();
        }
        return View(row);
    }

    private static bool ValidChoice(FiscalChoice? choice) => choice is not null &&
        choice.Id is { Length: >= 8 and <= 31 } && choice.Id.StartsWith("custom-", StringComparison.Ordinal) &&
        choice.Id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-') &&
        ApiSupport.Text(choice.Label, 100) && ApiSupport.Optional(choice.Note, 240) &&
        choice.Source is null && choice.Code is null && choice.Rate is >= 0 and <= 100 && decimal.Round(choice.Rate.Value, 4) == choice.Rate &&
        (choice.Group switch
        {
            "VAT" => choice.Classification is "VATable" or "VATExempt" or "ZeroRated" or "NonVAT" or "Other" &&
                (choice.Classification == "VATable"
                    ? choice.Rate > 0 && choice.Treatment is "Inclusive" or "Exclusive"
                    : choice.Rate == 0 && choice.Treatment == "Exclusive"),
            "WHT" => choice.Rate > 0 && choice.Classification is "CreditableWithholding" or "WithholdingVAT" &&
                choice.Treatment is "NetSales" or "GrossTotal",
            "Discount" => choice.Rate > 0 && choice.Classification is "Commercial" or "OtherStatutory" &&
                choice.Treatment is "Line" or "Document",
            _ => false
        });

    private static IResult Conflict() => ApiSupport.Problem(409, "Platform defaults changed. Reload before publishing.");
}
