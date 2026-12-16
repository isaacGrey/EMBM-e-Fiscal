using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Reporting;

internal static partial class CompanyReports
{
    private sealed class SalesValue
    {
        public Guid ReferenceId { get; init; }
        public required string Label { get; init; }
        public required string Currency { get; init; }
        public int Month { get; init; }
        public bool Credit { get; init; }
        public decimal Quantity { get; init; }
        public decimal Net { get; init; }
        public decimal Discount { get; init; }
        public decimal Vatable { get; init; }
        public decimal Exempt { get; init; }
        public decimal ZeroRated { get; init; }
        public decimal NonVat { get; init; }
        public decimal Vat { get; init; }
    }

    private sealed class SalesTotals<TKey>
    {
        public required TKey Key { get; init; }
        public required string Label { get; init; }
        public decimal GrossSales { get; init; }
        public decimal Discount { get; init; }
        public decimal Credits { get; init; }
        public decimal NetSales { get; init; }
        public decimal Vatable { get; init; }
        public decimal Exempt { get; init; }
        public decimal ZeroRated { get; init; }
        public decimal NonVat { get; init; }
        public decimal Vat { get; init; }
        public decimal Quantity { get; init; }
    }

    private static IQueryable<SalesValue> SaleValues(IQueryable<FiscalDocument> docs) => docs.Select(x => new SalesValue
    {
        ReferenceId = x.CustomerId, Label = x.CustomerCode + " · " + x.CustomerName, Currency = x.Currency,
        Month = x.Date.Year * 100 + x.Date.Month, Credit = x.Type == "CreditMemo", Quantity = 0m,
        Net = x.Total - x.Vat, Discount = x.CommercialDiscount + x.StatutoryDiscount,
        Vatable = x.VatableSales, Exempt = x.ExemptSales, ZeroRated = x.ZeroRatedSales, NonVat = x.NonVatSales, Vat = x.Vat
    });

    private static IQueryable<SalesValue> ItemValues(IQueryable<FiscalDocument> docs, EfiscalDbContext db, Guid? item) =>
        from line in db.FiscalDocumentLines.AsNoTracking()
        join doc in docs on new { line.SubscriberId, line.CompanyId, Id = line.DocumentId } equals new { doc.SubscriberId, doc.CompanyId, doc.Id }
        where item == null || line.ItemId == item
        select new SalesValue
        {
            ReferenceId = line.ItemId,
            Label = line.ItemCode + " · " + line.Description,
            Currency = doc.Currency, Month = doc.Date.Year * 100 + doc.Date.Month, Credit = doc.Type == "CreditMemo",
            Quantity = line.Quantity * line.BaseFactor, Net = line.Total - line.Vat,
            Discount = line.CommercialDiscount + line.StatutoryDiscount, Vatable = line.VatableSales,
            Exempt = line.ExemptSales, ZeroRated = line.ZeroRatedSales, NonVat = line.NonVatSales, Vat = line.Vat
        };

    private static IQueryable<SalesTotals<TKey>> Summarize<TKey>(IQueryable<IGrouping<TKey, SalesValue>> groups) =>
        groups.Select(g => new SalesTotals<TKey>
        {
            Key = g.Key, Label = g.Max(x => x.Label)!,
            GrossSales = g.Sum(x => x.Credit ? 0 : x.Net + x.Discount),
            Discount = g.Sum(x => x.Credit ? 0 : x.Discount), Credits = g.Sum(x => x.Credit ? x.Net : 0),
            NetSales = g.Sum(x => x.Credit ? -x.Net : x.Net),
            Vatable = g.Sum(x => x.Credit ? -x.Vatable : x.Vatable), Exempt = g.Sum(x => x.Credit ? -x.Exempt : x.Exempt),
            ZeroRated = g.Sum(x => x.Credit ? -x.ZeroRated : x.ZeroRated), NonVat = g.Sum(x => x.Credit ? -x.NonVat : x.NonVat),
            Vat = g.Sum(x => x.Credit ? -x.Vat : x.Vat), Quantity = g.Sum(x => x.Credit ? -x.Quantity : x.Quantity)
        });

    private static readonly Dictionary<string, string> ReportNames = new(StringComparer.Ordinal)
    {
        ["sales-register"] = "Sales Register", ["sales-summary"] = "Sales Summary", ["sales-customer"] = "Sales by Customer",
        ["sales-item"] = "Sales by Item", ["order-register"] = "Sales Order Register", ["memo-register"] = "Credit Memo Register",
        ["vat-summary"] = "VAT Sales Summary", ["discount-summary"] = "Discount Summary", ["activity-register"] = "Sales and Credit Memo Detail"
    };

    internal static string ReportTitle(string key) => ReportNames.GetValueOrDefault(key, "Accounting report");

    private static async Task<IResult> Accounting(Guid subscriber, Guid company, Guid? branch, DateOnly from, DateOnly through,
        string report, Guid? customer, Guid? item, string? currency, int? page, string? export, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (await Scope(subscriber, company, branch, http, db, ct) is not { } scope ||
            !scope.Grant.Grants.Contains("Reports.View") || export is not null && !scope.Grant.Grants.Contains(DocumentEndpoints.ExportPermission))
            return TenantAccess.Missing();
        if (!ReportNames.TryGetValue(report, out var title) || !ValidPeriod(from, through) || page is < 1 or > 10000 ||
            export is not (null or "xlsx" or "pdf") || currency is not null && (currency.Length != 3 || currency.Any(c => c is < 'A' or > 'Z')))
            return ApiSupport.Invalid("report", "Select a supported report, currency and date range of up to one year.");
        string[] requested = report switch
        {
            "sales-register" => ["SalesInvoice"],
            "order-register" => ["SalesOrder"],
            "memo-register" => ["CreditMemo"],
            _ => ["SalesInvoice", "CreditMemo"]
        };
        var types = VisibleTypes(scope).Intersect(requested).ToArray();
        if (types.Length == 0) return TenantAccess.Missing();
        var docs = Documents(db, subscriber, company, branch, from, through, types);
        if (customer.HasValue) docs = docs.Where(x => x.CustomerId == customer);
        if (currency is not null) docs = docs.Where(x => x.Currency == currency);
        if (item is Guid itemId && report != "sales-item")
            docs = docs.Where(x => x.Lines.Any(line => line.ItemId == itemId));
        var index = page ?? 1;
        var size = export is null ? 25 : 1000;
        var offset = export is null ? (index - 1) * size : 0;
        var salesRegister = report == "sales-register";
        var signedCredits = report == "activity-register";
        Report rows;
        Row[] grandTotals;
        if (report.EndsWith("-register", StringComparison.Ordinal))
        {
            var columns = Columns.Where(x => x.Key is "date" or "number" or "customer" or "branch" or "currency" or "discount" or "vat" or "total" ||
                x.Key == "type" && signedCredits || x.Key == "amountDue" && !salesRegister).ToList();
            if (salesRegister)
            {
                columns.Insert(columns.FindIndex(x => x.Key == "discount"), ("grossVatInclusive", "Gross Sales VAT Inclusive", true));
                columns[^1] = ("netSales", "Net Sales Amount", true);
            }
            rows = await Details(docs, db, [..columns], offset, size + 1, ct, salesRegister, signedCredits);
            var registerTotals = await ReportDocuments(docs, salesRegister).GroupBy(x => x.Document.Currency).OrderBy(g => g.Key).Select(g => new
            {
                Currency = g.Key, Gross = g.Sum(x => x.GrossVatInclusive),
                Discount = g.Sum(x => (signedCredits && x.Document.Type == "CreditMemo" ? -1m : 1m) * (x.Document.CommercialDiscount + x.Document.StatutoryDiscount)),
                Vat = g.Sum(x => signedCredits && x.Document.Type == "CreditMemo" ? -x.Document.Vat : x.Document.Vat),
                Total = g.Sum(x => signedCredits && x.Document.Type == "CreditMemo" ? -x.Document.Total : x.Document.Total),
                Due = g.Sum(x => signedCredits && x.Document.Type == "CreditMemo" ? -x.Document.AmountDue : x.Document.AmountDue)
            }).ToArrayAsync(ct);
            grandTotals = registerTotals.Select(x => new Row(columns.Select(column => column.Key switch
            {
                "date" => "Grand total", "currency" => x.Currency, "discount" => Money(x.Discount), "vat" => Money(x.Vat),
                "grossVatInclusive" => Money(x.Gross), "netSales" => Money(x.Total - x.Vat),
                "total" => Money(x.Total), "amountDue" => Money(x.Due), _ => ""
            }).ToArray())).ToArray();
        }
        else
        {
            var values = report == "sales-item" ? ItemValues(docs, db, item) : SaleValues(docs);
            var totals = await Summarize(values.GroupBy(x => x.Currency)).OrderBy(x => x.Key).ToArrayAsync(ct);
            var grouping = report switch { "sales-customer" => "Customer", "sales-item" => "Item", _ => "Month" };
            var byReference = grouping != "Month";
            var grouped = await Summarize(values.GroupBy(x => new
            {
                x.Currency, Month = byReference ? 0 : x.Month, Reference = byReference ? x.ReferenceId.ToString() : ""
            })).OrderBy(x => x.Key.Currency).ThenBy(x => x.Key.Month).ThenBy(x => x.Label).ThenBy(x => x.Key.Reference)
                .Skip(offset).Take(size + 1).ToArrayAsync(ct);
            var columns = AccountingColumns(grouping, report);
            rows = new(columns, grouped.Select(x =>
            {
                var cells = AccountingCells(x, byReference ? x.Label : Month(x.Key.Month), x.Key.Currency, report);
                return new Row(cells, Filter: grouping == "Customer" ? new("customer", Guid.Parse(x.Key.Reference), x.Key.Currency, null) :
                    grouping == "Item" ? new("item", Guid.Parse(x.Key.Reference), x.Key.Currency, null) :
                    new("month", null, x.Key.Currency, Month(x.Key.Month)));
            }).ToArray());
            grandTotals = totals.Select(x => new Row(AccountingCells(x, "Grand total", x.Key, report))).ToArray();
        }
        if (export is null)
            return Results.Ok(new { title, page = index, hasMore = rows.Rows.Length > size,
                columns = rows.Columns.Select(x => new { x.Key, x.Label, x.Numeric }), items = rows.Rows.Take(size),
                grandTotals, includesCreditMemos = types.Contains("CreditMemo") });
        if (rows.Rows.Length > size) return ApiSupport.Invalid("export", "Filter the report to 1,000 rows or fewer.");
        var labels = rows.Columns.Select(x => x.Label).ToArray();
        var data = rows.Rows.Concat(grandTotals).Select(x => x.Values).ToArray();
        IResult file;
        if (export == "pdf")
        {
            var companyName = await db.Companies.Where(x => x.SubscriberId == subscriber && x.Id == company)
                .Select(x => x.RegisteredName).SingleAsync(ct);
            file = Results.File(AccountingReportPdf.Render(title, companyName, $"{Iso(from)} to {Iso(through)}", labels, data,
                rows.Columns.Select(x => x.Numeric).ToArray(), signedCredits), "application/pdf", report + ".pdf");
        }
        else
        {
            var indices = rows.Columns.Select((column, i) => (column, i)).Where(x => x.column.Numeric).Select(x => x.i).ToHashSet();
            var money = indices.Where(i => rows.Columns[i].Key != "quantity").ToHashSet();
            file = Results.File(MasterSpreadsheet.Write([labels, ..data], "xlsx", title, indices, decimalColumns: money,
                accountingNegatives: signedCredits),
                MasterSpreadsheet.ExcelMediaType, report + ".xlsx");
        }
        db.SecurityAudits.Add(new Modules.Identity.SecurityAudit
        {
            Action = "Reports.Exported." + report, ActorId = http.UserId(), SubscriberId = subscriber, CompanyId = company,
            BranchId = branch, At = DateTimeOffset.UtcNow, Endpoint = $"/reports/{report}/{Iso(from)}/{Iso(through)}", Method = export.ToUpperInvariant(), StatusCode = 200
        });
        await db.SaveChangesAsync(ct);
        return file;
    }

    private static (string Key, string Label, bool Numeric)[] AccountingColumns(string grouping, string report)
    {
        (string, string, bool)[] common = [("group", grouping, false), ("currency", "Currency", false)];
        return report switch
        {
            "vat-summary" => [..common, ("vatable", "VATable sales", true), ("zeroRated", "Zero-rated sales", true),
                ("exempt", "VAT-exempt sales", true), ("nonVat", "Non-VAT sales", true), ("vat", "Output VAT", true)],
            "discount-summary" => [..common, ("gross", "Gross sales ex VAT", true), ("discount", "Invoice discounts", true),
                ("credits", "Credit memos ex VAT", true), ("net", "Net sales ex VAT", true)],
            _ => [..common, ..(report == "sales-item" ? new[] { ("quantity", "Net base units", true) } : []),
                ("gross", "Gross sales ex VAT", true), ("credits", "Credit memos ex VAT", true), ("net", "Net sales ex VAT", true)]
        };
    }

    private static string[] AccountingCells<TKey>(SalesTotals<TKey> values, string label, string currency, string report) => report switch
    {
        "vat-summary" => [label, currency, Money(values.Vatable), Money(values.ZeroRated), Money(values.Exempt), Money(values.NonVat), Money(values.Vat)],
        "discount-summary" => [label, currency, Money(values.GrossSales), Money(values.Discount), Money(values.Credits), Money(values.NetSales)],
        _ => [label, currency, ..(report == "sales-item" ? new[] { Money(values.Quantity) } : []),
            Money(values.GrossSales), Money(values.Credits), Money(values.NetSales)]
    };

    private static string Month(int value) => FormattableString.Invariant($"{value / 100:D4}-{value % 100:D2}");
}
