using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.Documents.DocumentRules;
using static Embm.EFiscal.Api.Modules.MasterData.MasterRegistry;

namespace Embm.EFiscal.Api.Modules.Documents;

internal static class DocumentLineImport
{
    private const int MaxLines = 100;
    private static readonly string[] Columns = ["itemCode", "quantity", "unitCode", "unitPrice", "taxGroupCode", "discountCodes", "accountCode", "description"];
    private static readonly string[] Kinds = ["items", "units", "tax-groups", "discount-groups", "accounts"];

    public static void MapLineImport(this RouteGroupBuilder routes)
    {
        routes.MapGet("/{type}/line-template", Template).WithMetadata(new CompanyActivity.TransientOperation());
        routes.MapPost("/{type}/line-import", Import).DisableAntiforgery().WithMetadata(new CompanyActivity.TransientOperation());
    }

    private static async Task<DocumentAccess?> Access(Guid subscriber, Guid company, string type, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (type is not ("SalesInvoice" or "SalesOrder")) return null;
        var access = await DocumentEndpoints.Access(subscriber, company, Permission(type, true), http, db, ct);
        return access?.Grant.Subscriber.Status == CommercialStatus.Active ? access : null;
    }

    private static async Task<IResult> Template(Guid subscriber, Guid company, string type, HttpContext http,
        EfiscalDbContext db, CancellationToken ct) => await Access(subscriber, company, type, http, db, ct) is not null
            ? Results.File(MasterSpreadsheet.Write([Columns], "xlsx", "Line items", textTemplate: true), MasterSpreadsheet.ExcelMediaType, $"{type}-lines-template.xlsx")
            : TenantAccess.Missing();

    private static async Task<IResult> Import(Guid subscriber, Guid company, string type, HttpContext http,
        EfiscalDbContext db, MasterRegistry registry, CancellationToken ct)
    {
        var access = await Access(subscriber, company, type, http, db, ct);
        if (access is null) return TenantAccess.Missing();
        if (!http.Request.HasFormContentType || http.Request.ContentLength is > MasterImport.MaxFileBytes + 32768)
            return ApiSupport.Invalid("file", "Upload one XLSX workbook, up to 2 MB.");
        try
        {
            var form = await http.Request.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (file is null || form.Files.Count != 1 || file.Length is <= 0 or > MasterImport.MaxFileBytes ||
                !Path.GetExtension(file.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
                return ApiSupport.Invalid("file", "Upload one XLSX workbook, up to 2 MB.");
            using var contents = new MemoryStream();
            await file.CopyToAsync(contents, ct);
            var rows = MasterSpreadsheet.Read(contents.ToArray(), "xlsx");
            Need(rows.Count is >= 2 and <= MaxLines + 1, "file", "Enter between 1 and 100 item rows under the template header.");
            var headers = rows[0].Select(x => x.Trim()).ToArray();
            Need(headers.Length == headers.Distinct().Count() && headers.All(Columns.Contains) && headers.Contains("itemCode") && headers.Contains("quantity"),
                "file", "Use unique column names from the template. Include itemCode and quantity.");

            var cells = rows.Skip(1).Select(row => headers.Select((header, index) => (header, value: index < row.Length ? row[index].Trim() : ""))
                .ToDictionary(x => x.header, x => x.value)).ToArray();
            var codes = cells.SelectMany(row => new[] { Value(row, "itemCode"), Value(row, "unitCode"), Value(row, "taxGroupCode"), Value(row, "accountCode") }
                .OfType<string>().Concat(DiscountCodes(row))).Select(x => x.ToUpperInvariant()).Distinct().ToArray();
            var kinds = MasterSchema.Definitions.Where(x => Kinds.Contains(x.Key) && access.Grant.Grants.Contains(x.Read)).Select(x => x.Key).ToArray();
            var records = await registry.Scope(subscriber, company).AsNoTracking()
                .Where(x => x.Active && kinds.Contains(x.Kind) && codes.Contains(x.Code))
                .Select(x => new { x.Kind, x.Code, x.Id }).ToArrayAsync(ct);
            var lookup = records.ToDictionary(x => (x.Kind, x.Code), x => x.Id);
            Guid? Resolve(string kind, string field, string? code)
            {
                if (code is null) return null;
                Need(lookup.TryGetValue((kind, code.ToUpperInvariant()), out var id), field, "Use an active code from this company.");
                return id;
            }

            var lines = new List<object>();
            var errors = new List<MasterImportError>();
            for (var index = 0; index < cells.Length; index++)
            {
                try
                {
                    var row = cells[index];
                    Need(rows[index + 1].Length <= headers.Length, "file", "The row has extra columns.");
                    var code = Value(row, "itemCode");
                    Need(code is not null, "itemCode", "Enter the item code.");
                    var quantity = Value(row, "quantity");
                    FinancialRules.Quantity(quantity);
                    var price = Value(row, "unitPrice");
                    Need(price is null || MasterSchema.DecimalText(price, out var value) && value >= 0, "unitPrice", "Enter a non-negative unit price.");
                    var discountCodes = DiscountCodes(row);
                    Need(discountCodes.Length <= 20 && discountCodes.Distinct(StringComparer.OrdinalIgnoreCase).Count() == discountCodes.Length,
                        "discountCodes", "Use up to 20 distinct discount codes.");
                    var description = Value(row, "description");
                    Need(ApiSupport.Optional(description, 600), "description", "Enter up to 600 characters.");
                    lines.Add(new { itemId = Resolve("items", "itemCode", code), quantity, unitPrice = price, description,
                        unitId = Resolve("units", "unitCode", Value(row, "unitCode")), taxGroupId = Resolve("tax-groups", "taxGroupCode", Value(row, "taxGroupCode")),
                        discountGroupIds = Value(row, "discountCodes") is null ? null : discountCodes.Select(x => Resolve("discount-groups", "discountCodes", x)).ToArray(),
                        accountId = Resolve("accounts", "accountCode", Value(row, "accountCode")) });
                }
                catch (MasterValidation error) { errors.Add(new(index + 2, error.Field, error.Message)); }
            }
            return Results.Ok(new { lines = errors.Count == 0 ? lines : [], errors });
        }
        catch (MasterValidation error) { return ApiSupport.Invalid(error.Field, error.Message); }
        catch (InvalidDataException) { return ApiSupport.Invalid("file", "The workbook is invalid or exceeds the spreadsheet limits."); }
    }

    private static string? Value(Dictionary<string, string> row, string field) =>
        row.TryGetValue(field, out var value) && value.Length > 0 ? value : null;

    private static string[] DiscountCodes(Dictionary<string, string> row) => Value(row, "discountCodes") is { } value &&
        !value.Equals("!NONE", StringComparison.OrdinalIgnoreCase) ? value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];
}
