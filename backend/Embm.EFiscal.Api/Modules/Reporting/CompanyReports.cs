using System.Globalization;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Billing;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Reporting;

internal static partial class CompanyReports
{
    private static readonly (string Key, string Label, bool Numeric)[] Columns =
    [
        ("date", "Document date", false), ("type", "Document type", false), ("number", "Number", false),
        ("customer", "Customer", false), ("branch", "Branch", false), ("currency", "Currency", false),
        ("gross", "Gross sales", true), ("discount", "Discounts", true), ("vat", "VAT", true),
        ("withholding", "Withholding", true), ("total", "Total", true), ("amountDue", "Amount due", true), ("credits", "Credits used", true)
    ];

    internal static void MapCompanyReports(this WebApplication app)
    {
        var group = app.MapGroup("/api/workspace/{subscriber:guid}/companies/{company:guid}/reports")
            .RequireAuthorization("customer").AddEndpointFilter(ApiSupport.Protect).WithTags("Company reports");
        group.MapGet("/dashboard", Dashboard);
        group.MapGet("/builder", Build);
        group.MapGet("/builder/columns", BuilderColumns);
        group.MapGet("/accounting", Accounting);
    }

    internal static bool ValidPeriod(DateOnly from, DateOnly through) =>
        from.Year >= 2000 && through >= from && through.DayNumber - from.DayNumber <= 366;

    private static async Task<DocumentAccess?> Scope(Guid subscriber, Guid company, Guid? branch, HttpContext http,
        EfiscalDbContext db, CancellationToken ct)
    {
        var scope = await DocumentEndpoints.Access(subscriber, company, Permissions.CompanyView, http, db, ct, existingRecords: true);
        if (scope is null || branch.HasValue && !await db.Branches.AnyAsync(x => x.SubscriberId == subscriber &&
                x.CompanyId == company && x.Id == branch, ct)) return null;
        return scope;
    }

    private static string[] VisibleTypes(DocumentAccess scope) => DocumentRules.Types
        .Where(type => scope.Grant.Grants.Contains(DocumentRules.Permission(type, false))).ToArray();

    private static IQueryable<FiscalDocument> Documents(EfiscalDbContext db, Guid subscriber, Guid company,
        Guid? branch, DateOnly from, DateOnly through, string[] types) =>
        db.FiscalDocuments.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company &&
            (!branch.HasValue || x.BranchId == branch) && types.Contains(x.Type) && x.Date >= from && x.Date <= through);

    private static async Task<IResult> Dashboard(Guid subscriber, Guid company, Guid? branch, DateOnly from, DateOnly through, string? currency,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (await Scope(subscriber, company, branch, http, db, ct) is not { } scope) return TenantAccess.Missing();
        if (!ValidPeriod(from, through)) return ApiSupport.Invalid("period", "Select a date range of up to one year.");
        var types = VisibleTypes(scope);
        var docs = Documents(db, subscriber, company, branch, from, through, types);
        var totals = await docs.GroupBy(x => new { x.Type, x.Currency }).OrderBy(x => x.Key.Type).ThenBy(x => x.Key.Currency)
            .Select(g => new { g.Key.Type, g.Key.Currency, count = g.LongCount(), total = g.Sum(x => x.Total),
                vat = g.Sum(x => x.Vat), discount = g.Sum(x => x.CommercialDiscount + x.StatutoryDiscount),
                withholding = g.Sum(x => x.IncomeWithholding + x.VatWithholding), amountDue = g.Sum(x => x.AmountDue) }).ToArrayAsync(ct);
        var trend = await docs.GroupBy(x => new { x.Date, x.Type }).OrderBy(x => x.Key.Date)
            .Select(g => new { g.Key.Date, g.Key.Type, count = g.LongCount() }).ToArrayAsync(ct);
        var recent = await docs.OrderByDescending(x => x.CommittedAt).ThenBy(x => x.Id).Take(8)
            .Select(x => new { x.Id, x.Type, x.Number, x.CustomerName, x.Currency, x.Total, x.Date }).ToArrayAsync(ct);
        var sales = SaleValues(docs.Where(x => x.Type != "SalesOrder"));
        var revenue = await Summarize(sales.GroupBy(x => x.Currency)).OrderBy(x => x.Key).ToArrayAsync(ct);
        var monthly = await Summarize(sales.GroupBy(x => new { x.Currency, x.Month })).OrderBy(x => x.Key.Month).ToArrayAsync(ct);
        var monthlyInvoices = await docs.Where(x => x.Type == "SalesInvoice").GroupBy(x => new { x.Currency, Month = x.Date.Year * 100 + x.Date.Month })
            .OrderBy(group => group.Key.Month).Select(group => new { group.Key.Currency, group.Key.Month,
                netSales = group.Sum(x => x.Total - x.Vat) }).ToArrayAsync(ct);
        var rankingCurrency = revenue.Any(x => x.Key == currency) ? currency : revenue.FirstOrDefault()?.Key;
        var customers = await Summarize(sales.Where(x => x.Currency == rankingCurrency).GroupBy(x => new { x.Currency, x.ReferenceId }))
            .OrderByDescending(x => x.NetSales).ThenBy(x => x.Key.ReferenceId).Take(5).ToArrayAsync(ct);
        var items = await Summarize(ItemValues(docs.Where(x => x.Type != "SalesOrder" && x.Currency == rankingCurrency), db, null)
            .GroupBy(x => new { x.Currency, x.ReferenceId })).OrderByDescending(x => x.NetSales).ThenBy(x => x.Key.ReferenceId)
            .Take(5).ToArrayAsync(ct);
        var wallet = await db.CreditWallets.Where(x => x.SubscriberId == subscriber).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct);
        var credits = wallet is Guid id ? await http.RequestServices.GetRequiredService<CreditEngine>().Available(id, DateTimeOffset.UtcNow, ct) : 0;
        return Results.Ok(new { types, totals, trend, recent, revenue, monthly, monthlyInvoices, customers, items, credits });
    }

    private static async Task<IResult> Build(Guid subscriber, Guid company, Guid? branch, DateOnly from, DateOnly through,
        string? type, Guid? customer, string? layout, string? groupBy, string? columns, int? page, bool? export, string? delivery,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (await Scope(subscriber, company, branch, http, db, ct) is not { } scope ||
            !scope.Grant.Grants.Contains("Reports.View") || export == true && !scope.Grant.Grants.Contains(DocumentEndpoints.ExportPermission))
            return TenantAccess.Missing();
        var types = VisibleTypes(scope);
        if (types.Length == 0 || type is not null && !types.Contains(type)) return TenantAccess.Missing();
        if (!ValidPeriod(from, through) || page is < 1 or > 10000 || layout is not (null or "detail" or "summary") ||
            groupBy is not (null or "type" or "date" or "month" or "customer" or "branch") ||
            delivery is not (null or "AcceptedByProvider" or "Delivered" or "RequiresReview" or "PendingPdf" or "Queued" or
                "Sending" or "Failed" or "RetryScheduled" or "Bounced") ||
            !ApiSupport.Optional(columns, 3000))
            return ApiSupport.Invalid("report", "Choose a supported report layout, filters and date range of up to one year.");
        var keys = columns?.Split(',') ?? Columns.Select(x => x.Key).ToArray();
        var documentTypes = type is null ? types : [type];
        var custom = layout != "summary" && keys.Any(key => key.StartsWith("custom.", StringComparison.Ordinal))
            ? await CustomColumns(db, subscriber, company, scope, documentTypes, ct) : [];
        var allowed = Columns.Concat(custom.Select(field => (field.Key, field.Label, false))).ToDictionary(column => column.Key);
        if (keys.Length > 40 || keys.Distinct().Count() != keys.Length || !keys.All(allowed.ContainsKey))
            return ApiSupport.Invalid("columns", "Choose supported report columns.");
        var chosen = keys.Select(key => allowed[key]).ToArray();
        var docs = Documents(db, subscriber, company, branch, from, through, documentTypes);
        if (customer.HasValue) docs = docs.Where(x => x.CustomerId == customer);
        if (delivery is not null) docs = docs.Where(x => db.DocumentProcessing.Any(p => p.SubscriberId == subscriber &&
            p.CompanyId == company && p.DocumentId == x.Id && p.ElectronicDelivery == delivery));
        var index = page ?? 1;
        var offset = export == true ? 0 : (index - 1) * 25;
        var size = export == true ? 1000 : 25;
        var rows = layout == "summary"
            ? await Summary(docs, db.Branches.Where(x => x.SubscriberId == subscriber && x.CompanyId == company),
                groupBy ?? "type", offset, size + 1, ct)
            : await Details(docs, db, chosen, offset, size + 1, ct, custom: custom.ToDictionary(field => field.Key));
        var totals = await docs.GroupBy(x => x.Currency).OrderBy(g => g.Key)
            .Select(g => new { currency = g.Key, count = g.LongCount(), credits = g.Sum(x => (long)x.Credits),
                gross = g.Sum(x => x.GrossSales), discount = g.Sum(x => x.CommercialDiscount + x.StatutoryDiscount),
                vat = g.Sum(x => x.Vat), withholding = g.Sum(x => x.IncomeWithholding + x.VatWithholding),
                total = g.Sum(x => x.Total), amountDue = g.Sum(x => x.AmountDue) }).ToArrayAsync(ct);
        if (export != true)
            return Results.Ok(new { page = index, hasMore = rows.Rows.Length > size,
                columns = rows.Columns.Select(x => new { x.Key, x.Label, x.Numeric }), items = rows.Rows.Take(size), totals });
        if (rows.Rows.Length > size) return ApiSupport.Invalid("export", "Filter your report to 1,000 rows or fewer.");
        var numeric = rows.Columns.Select((x, i) => (x, i)).Where(x => x.x.Numeric).Select(x => x.i).ToHashSet();
        var monetary = numeric.Where(index => rows.Columns[index].Key is not ("count" or "credits")).ToHashSet();
        string[] TotalsRow(string currency, long count, long credits, string gross, string discount, string vat, string withholding, string total, string amountDue) =>
            rows.Columns.Select(x => x.Key switch
            {
                "currency" => currency, "count" => count.ToString(CultureInfo.InvariantCulture), "credits" => credits.ToString(CultureInfo.InvariantCulture),
                "gross" => gross, "discount" => discount, "vat" => vat, "withholding" => withholding,
                "total" => total, "amountDue" => amountDue, _ => x == rows.Columns.FirstOrDefault(y => !y.Numeric && y.Key != "currency") ? "Report total" : ""
            }).ToArray();
        return Results.File(MasterSpreadsheet.Write([rows.Columns.Select(x => x.Label).ToArray(), ..rows.Rows.Select(x => x.Values),
            ..totals.Select(row => TotalsRow(row.currency, row.count, row.credits, DocumentRules.Money(row.gross), DocumentRules.Money(row.discount),
                DocumentRules.Money(row.vat), DocumentRules.Money(row.withholding), DocumentRules.Money(row.total), DocumentRules.Money(row.amountDue)))],
            "xlsx", "Custom report", numeric, decimalColumns: monetary), MasterSpreadsheet.ExcelMediaType, "efiscal-custom-report.xlsx");
    }

    private sealed record DrillFilter(string Kind, Guid? Id, string Currency, string? Month);
    private sealed record Row(string[] Values, Guid? Id = null, string? Type = null, DrillFilter? Filter = null);
    private sealed record Report((string Key, string Label, bool Numeric)[] Columns, Row[] Rows);
    private sealed class ReportDocument
    {
        public required FiscalDocument Document { get; init; }
        public decimal GrossVatInclusive { get; init; }
    }

    private static IQueryable<ReportDocument> ReportDocuments(IQueryable<FiscalDocument> docs, bool includeGrossVat) =>
        docs.Select(x => new ReportDocument
        {
            Document = x,
            GrossVatInclusive = includeGrossVat ? x.Lines.Sum(line =>
                line.Terms.GetProperty("classification").GetString() == "VATable" &&
                !line.Terms.GetProperty("inclusive").GetBoolean()
                    ? line.Gross + Math.Round(line.Gross * 0.12m, x.Precision) : line.Gross) : 0m
        });

    private static async Task<Report> Details(IQueryable<FiscalDocument> docs, EfiscalDbContext db,
        (string Key, string Label, bool Numeric)[] columns, int skip, int take, CancellationToken ct,
        bool includeGrossVat = false, bool signedCredits = false, Dictionary<string, CustomColumn>? custom = null)
    {
        var items = await ReportDocuments(docs.OrderByDescending(x => x.Date).ThenByDescending(x => x.CommittedAt).ThenBy(x => x.Id)
            .Skip(skip).Take(take), includeGrossVat).Select(x => new
            {
                x.Document, x.GrossVatInclusive,
                branch = db.Branches.Where(b => b.SubscriberId == x.Document.SubscriberId && b.CompanyId == x.Document.CompanyId && b.Id == x.Document.BranchId)
                    .Select(b => b.Name).FirstOrDefault()
            }).ToArrayAsync(ct);
        var headers = new Dictionary<Guid, System.Text.Json.JsonElement>();
        var lines = Enumerable.Empty<System.Text.Json.JsonElement>().ToLookup(_ => Guid.Empty);
        if (custom?.Count > 0 && items.Length > 0)
        {
            var ids = items.Select(item => item.Document.Id).ToArray();
            var subscriber = items[0].Document.SubscriberId;
            var company = items[0].Document.CompanyId;
            headers = await db.Set<FiscalDocumentSnapshot>().Where(row => row.SubscriberId == subscriber && row.CompanyId == company &&
                ids.Contains(row.DocumentId)).ToDictionaryAsync(row => row.DocumentId, row => row.Header, ct);
            lines = (await db.Set<FiscalDocumentLine>().Where(row => row.SubscriberId == subscriber && row.CompanyId == company &&
                ids.Contains(row.DocumentId)).OrderBy(row => row.Position).Select(row => new { row.DocumentId, row.Terms })
                .ToArrayAsync(ct)).ToLookup(row => row.DocumentId, row => row.Terms);
        }
        return new Report(columns, items.Select(item =>
        {
            var x = item.Document;
            var sign = signedCredits && x.Type == "CreditMemo" ? -1m : 1m;
            return new Row(columns.Select(col => col.Key switch
            {
                "date" => Iso(x.Date), "type" => TypeLabel(x.Type), "number" => x.Number, "customer" => x.CustomerName,
                "branch" => item.branch ?? "", "currency" => x.Currency, "gross" => Money(x.GrossSales),
                "grossVatInclusive" => Money(sign * item.GrossVatInclusive),
                "discount" => Money(sign * (x.CommercialDiscount + x.StatutoryDiscount)), "vat" => Money(sign * x.Vat),
                "netSales" => Money(sign * (x.Total - x.Vat)),
                "withholding" => Money(x.VatWithholding + x.IncomeWithholding), "total" => Money(sign * x.Total), "amountDue" => Money(sign * x.AmountDue),
                "credits" => x.Credits.ToString(CultureInfo.InvariantCulture),
                _ => custom?.TryGetValue(col.Key, out var field) == true
                    ? ReportField(field, x.Type, headers.GetValueOrDefault(x.Id), lines[x.Id]) : throw new InvalidOperationException()
            }).ToArray(), x.Id, x.Type);
        }).ToArray());
    }

    private static async Task<Report> Summary(IQueryable<FiscalDocument> docs, IQueryable<Branch> branches,
        string group, int skip, int take, CancellationToken ct)
    {
        var rows = await docs.GroupBy(x => new
            {
                x.Currency, x.Type,
                keyId = group == "customer" ? x.CustomerId : group == "branch" ? x.BranchId : (Guid?)null,
                date = group == "date" ? x.Date : (DateOnly?)null,
                month = group == "month" ? x.Date.Year * 100 + x.Date.Month : 0
            })
            .OrderBy(x => x.Key.Type).ThenBy(x => x.Key.date).ThenBy(x => x.Key.month).ThenBy(x => x.Key.keyId)
            .ThenBy(x => x.Key.Currency).Skip(skip).Take(take)
            .Select(x => new { x.Key, count = x.LongCount(), credits = x.Sum(d => (long)d.Credits), gross = x.Sum(d => d.GrossSales),
                discount = x.Sum(d => d.CommercialDiscount + d.StatutoryDiscount), vat = x.Sum(d => d.Vat),
                withholding = x.Sum(d => d.IncomeWithholding + d.VatWithholding), total = x.Sum(d => d.Total),
                due = x.Sum(d => d.AmountDue),
                customer = group == "customer" ? x.OrderByDescending(d => d.CommittedAt).ThenBy(d => d.Id)
                    .Select(d => d.CustomerCode + " · " + d.CustomerName).FirstOrDefault() : null }).ToArrayAsync(ct);
        var branchNames = new Dictionary<Guid, string>();
        if (group == "branch")
        {
            var ids = rows.Select(x => x.Key.keyId!.Value).Distinct().ToArray();
            branchNames = await branches.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        }
        var groupLabel = group switch { "date" => "Date", "month" => "Month", "customer" => "Customer", "branch" => "Branch", _ => "" };
        (string Key, string Label, bool Numeric)[] columns = [..(group == "type" ? [] : new[] { ("group", groupLabel, false) }),
            ("type", "Document type", false), ("currency", "Currency", false), ("count", "Documents", true), ..Columns[6..]];
        return new Report(columns, rows.Select(x =>
        {
            var label = group switch
            {
                "date" => Iso(x.Key.date!.Value), "month" => $"{x.Key.month / 100:D4}-{x.Key.month % 100:D2}",
                "customer" => x.customer ?? "", "branch" => branchNames.GetValueOrDefault(x.Key.keyId!.Value, ""), _ => ""
            };
            return new Row([..(group == "type" ? [] : new[] { label }), TypeLabel(x.Key.Type), x.Key.Currency,
                x.count.ToString(CultureInfo.InvariantCulture), Money(x.gross), Money(x.discount), Money(x.vat),
                Money(x.withholding), Money(x.total), Money(x.due), x.credits.ToString(CultureInfo.InvariantCulture)]);
        }).ToArray());
    }

    private static string TypeLabel(string type) => type switch { "SalesInvoice" => "Sales Invoice", "CreditMemo" => "Credit Memo", _ => "Sales Order" };
    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Money(decimal amount) => DocumentRules.Money(amount);
}
