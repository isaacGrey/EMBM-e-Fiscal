using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.MasterData;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Reporting;

internal static partial class CompanyReports
{
    private sealed record CustomColumn(string Key, string Label, string Kind, string Code);

    private static async Task<IResult> BuilderColumns(Guid subscriber, Guid company, HttpContext http,
        EfiscalDbContext db, CancellationToken ct)
    {
        if (await Scope(subscriber, company, null, http, db, ct) is not { } scope ||
            !scope.Grant.Grants.Contains("Reports.View") || VisibleTypes(scope).Length == 0)
            return Tenants.TenantAccess.Missing();
        var fields = await CustomColumns(db, subscriber, company, scope, VisibleTypes(scope), ct);
        return Results.Ok(fields.Select(field => new { field.Key, field.Label }));
    }

    private static async Task<CustomColumn[]> CustomColumns(EfiscalDbContext db, Guid subscriber, Guid company,
        DocumentAccess scope, string[] types, CancellationToken ct)
    {
        var kinds = new Dictionary<string, string>();
        if (scope.Grant.Grants.Contains("Customers.View")) kinds.Add("customers", "Customer");
        if (scope.Grant.Grants.Contains("Items.View")) kinds.Add("items", "Item");
        if (types.Contains("SalesOrder"))
        {
            kinds.Add("sales-order", "Sales Order");
            kinds.Add("sales-order-header", "Sales Order");
            kinds.Add("sales-order-line", "Sales Order line");
        }
        if (types.Contains("SalesInvoice"))
        {
            kinds.Add("sales-invoice-header", "Sales Invoice");
            kinds.Add("sales-invoice-line", "Sales Invoice line");
        }
        if (types.Contains("CreditMemo"))
        {
            kinds.Add("credit-memo-header", "Credit Memo");
            kinds.Add("credit-memo-line", "Credit Memo line");
        }
        var fields = await db.MasterRecords.AsNoTracking().Where(row => row.SubscriberId == subscriber && row.CompanyId == company &&
            row.Kind == "custom-fields").OrderBy(row => row.Name).ThenBy(row => row.Code).ToArrayAsync(ct);
        return fields.SelectMany(row => row.Data.Array("recordTypes").Select(value => value.GetString()).OfType<string>()
            .Where(kinds.ContainsKey).Distinct().Select(kind => new CustomColumn(
                $"custom.{kind}.{row.Code}", $"{kinds[kind]} · {row.Name}", kind, row.Code))).ToArray();
    }

    private static JsonElement Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var field) ? field : default;

    private static string ReportField(CustomColumn field, string type, JsonElement header, IEnumerable<JsonElement> lines)
    {
        static string Display(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "Yes",
            JsonValueKind.False => "No",
            _ => ""
        };
        string ReadValue(JsonElement parent, string key) => Display(Property(Property(parent, key), field.Code));
        if (field.Kind == "customers") return ReadValue(header, "customerReportFields");
        if (field.Kind == "items") return string.Join(" / ", lines.Select(line =>
        {
            var original = Property(line, "originalTerms");
            var item = Property(original.ValueKind == JsonValueKind.Object ? original : line, "item");
            return ReadValue(Property(item, "values"), "custom");
        }).Where(value => value.Length > 0).Distinct());

        var kind = type switch { "SalesInvoice" => "sales-invoice", "CreditMemo" => "credit-memo", _ => "sales-order" };
        if (field.Kind == kind && type == "SalesOrder")
            return string.Join(" / ", new[] { ReadValue(header, "custom") }.Concat(LineValues()).Where(value => value.Length > 0).Distinct());
        if (field.Kind == kind + "-header") return ReadValue(header, "custom");
        return field.Kind == kind + "-line" ? string.Join(" / ", LineValues().Where(value => value.Length > 0).Distinct()) : "";

        IEnumerable<string> LineValues() => lines.Select(line =>
            ReadValue(Property(line, type == "CreditMemo" ? "extensions" : "extra"), "custom"));
    }
}
