using Embm.EFiscal.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Embm.EFiscal.Api.Modules.MasterData;

internal sealed class FiscalDefaultsVersion
{
    public int Revision { get; set; }
    public string[] ChoiceIds { get; set; } = [];
    public string InvoicePaper { get; set; } = "A4";
    public int InvoiceVersion { get; set; } = 2;
    public DateTimeOffset? PublishedAt { get; set; }
    public Guid? PublishedBy { get; set; }
}

internal record FiscalChoice(string Id, string Group, string Label, string? Note = null, string? Source = null);
internal record FiscalDefaultsInput(int ExpectedRevision, string[]? ChoiceIds, string? InvoicePaper);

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
        .. RegulatoryCatalog.Rules.Where(x => x.DiscountRate.HasValue).Select(x =>
            new FiscalChoice(x.Id, "Discount", $"{x.Label} · {x.DiscountRate}%", x.Restrictions, x.Source)),
        new("commercial-5", "Discount", "Commercial line discount · 5%", "Company promotion.")
    ];

    public static async Task<FiscalDefaultsVersion> Current(EfiscalDbContext db, CancellationToken ct) =>
        await db.Set<FiscalDefaultsVersion>().AsNoTracking().OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct)
        ?? new FiscalDefaultsVersion { ChoiceIds = Choices.Select(x => x.Id).ToArray() };

    public static bool ValidPaper(string? paper) => paper is "A4" or "Letter";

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

    private static IResult View(FiscalDefaultsVersion row) =>
        Results.Ok(new { row.Revision, row.ChoiceIds, row.InvoicePaper, row.InvoiceVersion, row.PublishedAt, choices = Choices });

    private static async Task<IResult> Publish(FiscalDefaultsInput input, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (!ValidPaper(input.InvoicePaper)) return ApiSupport.Invalid("invoicePaper", "Choose A4 or Letter.");
        var selected = input.ChoiceIds;
        if (selected is null || selected.Length > Choices.Length || selected.Distinct().Count() != selected.Length ||
            selected.Any(id => !Choices.Any(choice => choice.Id == id)))
            return ApiSupport.Invalid("choiceIds", "Choose unique entries from the available fiscal defaults.");
        var current = await Current(db, ct);
        if (input.ExpectedRevision != current.Revision) return Conflict();
        if (current.InvoicePaper == input.InvoicePaper && current.ChoiceIds.ToHashSet().SetEquals(selected)) return View(current);
        var row = new FiscalDefaultsVersion
        {
            Revision = current.Revision + 1,
            ChoiceIds = Choices.Where(x => selected.Contains(x.Id)).Select(x => x.Id).ToArray(),
            InvoicePaper = input.InvoicePaper!,
            InvoiceVersion = current.InvoiceVersion + (current.InvoicePaper == input.InvoicePaper ? 0 : 1),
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

    private static IResult Conflict() => ApiSupport.Problem(409, "Platform defaults changed. Reload before publishing.");
}
