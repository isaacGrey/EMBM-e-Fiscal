using System.Data;
using System.Globalization;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Identity;
using Embm.EFiscal.Api.Modules.MasterData;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Reporting;

internal static partial class RegulatorAccess
{
    private static async Task<IResult> Revenue(string rdo, DateOnly from, DateOnly through, bool? export,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (!ValidRdoCode().IsMatch(rdo) || from.Year < 2000 || through < from || through.DayNumber - from.DayNumber > 366)
            return ApiSupport.Invalid("scope", "Choose a valid RDO and an inclusive range of up to one year.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = DateTimeOffset.UtcNow;
        var user = http.UserId();
        var eligible = Active(db, user, now).Where(g => g.RdoCode == rdo && g.Categories.Contains("documents") &&
            db.Subscribers.Any(s => s.Id == g.SubscriberId && s.DevelopmentFixture));
        var grants = await eligible.ToArrayAsync(ct);
        var canExport = grants.Length > 0 && grants.All(g => g.CanExport);
        if (grants.Length == 0 || export == true && !canExport) return Results.NotFound();

        var docs = InDistrict(db, db.FiscalDocuments.AsNoTracking().Where(doc =>
            doc.DevelopmentFixture && (doc.Type == "SalesInvoice" || doc.Type == "CreditMemo") &&
            doc.Date >= from && doc.Date <= through &&
            db.TaxpayerProfiles.Any(t => t.SubscriberId == doc.SubscriberId && t.CompanyId == doc.CompanyId) &&
            eligible.Any(g => g.SubscriberId == doc.SubscriberId && g.CompanyId == doc.CompanyId &&
                (g.BranchId == null || g.BranchId == doc.BranchId))), rdo);
        var rows = await (from doc in docs
                          join company in db.Companies on new { doc.SubscriberId, doc.CompanyId }
                              equals new { company.SubscriberId, CompanyId = company.Id }
                          group doc by new { doc.CompanyId, company.RegisteredName, doc.Currency, doc.Date.Year, doc.Date.Month } into month
                          select new
                          {
                              month.Key.CompanyId, month.Key.RegisteredName, month.Key.Currency, month.Key.Year, month.Key.Month,
                              Invoices = month.Count(d => d.Type == "SalesInvoice"),
                              CreditMemos = month.Count(d => d.Type == "CreditMemo"),
                              Sales = month.Sum(d => d.Type == "SalesInvoice" ? d.Total - d.Vat : 0m),
                              Credits = month.Sum(d => d.Type == "CreditMemo" ? d.Total - d.Vat : 0m)
                          }).ToArrayAsync(ct);
        var companies = rows.GroupBy(x => new { x.CompanyId, x.RegisteredName, x.Currency }).Select(group => new
        {
            group.Key.CompanyId, company = group.Key.RegisteredName, group.Key.Currency,
            invoices = group.Sum(x => x.Invoices), creditMemos = group.Sum(x => x.CreditMemos),
            sales = group.Sum(x => x.Sales), credits = group.Sum(x => x.Credits),
            netSales = group.Sum(x => x.Sales - x.Credits)
        }).OrderBy(x => x.Currency).ThenByDescending(x => x.netSales).ThenBy(x => x.company).ToArray();
        var monthly = rows.GroupBy(x => new { x.Currency, x.Year, x.Month })
            .OrderBy(g => g.Key.Currency).ThenBy(g => g.Key.Year).ThenBy(g => g.Key.Month)
            .Select(g => new { g.Key.Currency, month = $"{g.Key.Year:D4}-{g.Key.Month:D2}", netSales = g.Sum(x => x.Sales - x.Credits) })
            .ToArray();

        db.AddRange(grants.Select(grant => new RegulatorReadAudit
        {
            GrantId = grant.Id, UserId = user, SubscriberId = grant.SubscriberId, CompanyId = grant.CompanyId,
            BranchId = grant.BranchId, RdoCode = rdo, Category = "revenue", From = from, Through = through, Page = 1,
            Count = rows.Count(row => row.CompanyId == grant.CompanyId), Export = export == true, At = now
        }));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (export == true)
        {
            var culture = CultureInfo.InvariantCulture;
            List<string[]> table = [["RDO", "From", "Through", "Company", "Currency", "Sales Invoices", "Credit Memos",
                "Invoiced sales", "Credit Memo value", "Net sales"]];
            table.AddRange(companies.Select(row => new[]
            {
                rdo, from.ToString("yyyy-MM-dd", culture), through.ToString("yyyy-MM-dd", culture), row.company, row.Currency,
                row.invoices.ToString(culture), row.creditMemos.ToString(culture),
                row.sales.ToString(culture), row.credits.ToString(culture), row.netSales.ToString(culture)
            }));
            var workbook = MasterSpreadsheet.Write(table, "xlsx", "Company revenue",
                numericColumns: new HashSet<int> { 5, 6, 7, 8, 9 }, decimalColumns: new HashSet<int> { 7, 8, 9 },
                accountingNegatives: true);
            return Results.File(workbook, MasterSpreadsheet.ExcelMediaType, "efiscal-regulator-revenue.xlsx");
        }
        return Results.Ok(new { companies, monthly, canExport });
    }
}
