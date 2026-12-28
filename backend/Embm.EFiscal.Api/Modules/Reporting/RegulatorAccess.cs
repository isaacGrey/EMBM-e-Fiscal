using System.Data;
using System.Text.RegularExpressions;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.Identity;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Reporting;

internal sealed class RegulatorGrant
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public Guid SubscriberId { get; init; }
    public Guid CompanyId { get; init; }
    public Guid? BranchId { get; init; }
    public string? RdoCode { get; init; }
    public required string[] Categories { get; init; }
    public bool CanExport { get; init; }
    public required string Reference { get; init; }
    public DateTimeOffset StartsAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public Guid CreatedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? RevokedAt { get; set; }
}

internal sealed class RegulatorRestriction
{
    public Guid UserId { get; init; }
    public string? RdoCode { get; init; }
    public Guid? SubscriberId { get; init; }
    public Guid? CompanyId { get; init; }
}

internal sealed class RegulatorReadAudit
{
    public long Id { get; init; }
    public Guid GrantId { get; init; }
    public Guid UserId { get; init; }
    public Guid SubscriberId { get; init; }
    public Guid CompanyId { get; init; }
    public Guid? BranchId { get; init; }
    public string? RdoCode { get; init; }
    public required string Category { get; init; }
    public DateOnly From { get; init; }
    public DateOnly Through { get; init; }
    public int Page { get; init; }
    public int Count { get; init; }
    public bool Export { get; init; }
    public DateTimeOffset At { get; init; }
}

internal sealed class RegulatorGrantEvidence
{
    public Guid SubscriberId { get; init; }
    public Guid CompanyId { get; init; }
    public Guid GrantId { get; init; }
    public required string Filename { get; init; }
    public required string Sha256 { get; init; }
    public required byte[] Content { get; init; }
}

internal static partial class RegulatorAccess
{
    internal const string Setting = "Identity:EnableLocalRegulatorLogin";
    internal static readonly string[] CompanyCategories = ["master-data", "users", "connections", "templates"];
    internal static readonly string[] Categories = ["company", "documents", "tax-summary", "structured", "reconciliation", "reporting", "audit",
        "sales-orders", "delivery", "numbering", "authorizations", ..CompanyCategories];
    private const int PageSize = 50;
    internal sealed record Batch(Array Items, bool HasMore);

    internal static bool Enabled(IWebHostEnvironment environment, IConfiguration configuration) =>
        environment.IsDevelopment() && configuration.GetValue<bool>(Setting);

    internal static void Configure(ModelBuilder model)
    {
        model.Entity<RegulatorRestriction>(e =>
        {
            e.ToTable("RegulatorRestrictions", table => table.HasCheckConstraint("CK_RegulatorRestriction_Scope", """
                ("RdoCode" IS NOT NULL AND "SubscriberId" IS NULL AND "CompanyId" IS NULL) OR
                ("RdoCode" IS NULL AND "SubscriberId" IS NOT NULL AND "CompanyId" IS NOT NULL)
                """));
            e.HasKey(x => x.UserId);
            e.HasOne<User>().WithOne().HasForeignKey<RegulatorRestriction>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RdoReference>().WithMany().HasForeignKey(x => x.RdoCode).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Company>().WithMany().HasForeignKey(x => new { x.SubscriberId, x.CompanyId })
                .HasPrincipalKey(x => new { x.SubscriberId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RegulatorGrant>(e =>
        {
            e.ToTable("CompanyRegulatorGrants", table =>
            {
                table.HasCheckConstraint("CK_RegulatorGrant_Period", """ "ExpiresAt" > "StartsAt" """);
            });
            e.HasIndex(x => new { x.UserId, x.ExpiresAt });
            e.HasIndex(x => new { x.SubscriberId, x.CompanyId, x.CreatedAt });
            e.HasOne<TaxpayerProfile>().WithMany().HasForeignKey(x => new { x.SubscriberId, x.CompanyId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Company>().WithMany().HasForeignKey(x => new { x.SubscriberId, x.CompanyId })
                .HasPrincipalKey(x => new { x.SubscriberId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.SubscriberId, x.CompanyId, x.BranchId })
                .HasPrincipalKey(x => new { x.SubscriberId, x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RdoReference>().WithMany().HasForeignKey(x => x.RdoCode).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RegulatorReadAudit>(e =>
        {
            e.ToTable("CompanyRegulatorReadAudits");
            e.HasOne<RegulatorGrant>().WithMany().HasForeignKey(x => x.GrantId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<RegulatorGrantEvidence>(e =>
        {
            e.ToTable("CompanyRegulatorGrantEvidence", table =>
                table.HasCheckConstraint("CK_RegulatorGrantEvidence_Size", """ octet_length("Content") BETWEEN 1 AND 2097152 """));
            e.HasKey(x => new { x.SubscriberId, x.CompanyId, x.GrantId });
            e.HasOne<RegulatorGrant>().WithOne().HasForeignKey<RegulatorGrantEvidence>(x => new { x.SubscriberId, x.CompanyId, x.GrantId })
                .HasPrincipalKey<RegulatorGrant>(x => new { x.SubscriberId, x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Filename).HasMaxLength(180);
            e.Property(x => x.Sha256).HasMaxLength(64);
        });
    }

    internal static void MapRegulatorAccess(this WebApplication app)
    {
        if (!Enabled(app.Environment, app.Configuration)) return;
        var group = app.MapGroup("/api/bir").RequireAuthorization("regulator")
            .AddEndpointFilter(ApiSupport.Protect).RequireRateLimiting("connector-operation").WithTags("Development regulator");
        group.MapGet("/grants", Grants);
        group.MapGet("/records/{category}", Read);
        group.MapGet("/reports/revenue", Revenue);
    }

    private static IQueryable<RegulatorGrant> Active(EfiscalDbContext db, Guid user, DateTimeOffset now) =>
        db.Set<RegulatorGrant>().AsNoTracking().Where(x =>
            x.UserId == user && x.RdoCode != null && x.RevokedAt == null && x.StartsAt <= now && x.ExpiresAt > now &&
            !db.Set<RegulatorRestriction>().Any(s => s.UserId == x.UserId &&
                (s.RdoCode != null ? s.RdoCode != x.RdoCode : s.SubscriberId != x.SubscriberId || s.CompanyId != x.CompanyId)));

    internal static IQueryable<RdoAssignment> RegisteredRdos(EfiscalDbContext db, Guid subscriber, Guid company, DateOnly date) =>
        db.RdoAssignments.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company &&
            x.EffectiveFrom <= date && (x.EffectiveUntil == null || x.EffectiveUntil > date));

    private static IQueryable<FiscalDocument> InDistrict(EfiscalDbContext db, IQueryable<FiscalDocument> docs, string district) =>
        docs.Where(doc => db.RdoAssignments.Where(a => a.SubscriberId == doc.SubscriberId && a.CompanyId == doc.CompanyId &&
                (a.BranchId == null || a.BranchId == doc.BranchId) &&
                a.EffectiveFrom <= doc.Date && (a.EffectiveUntil == null || a.EffectiveUntil > doc.Date))
            .OrderByDescending(a => a.BranchId.HasValue).ThenByDescending(a => a.EffectiveFrom).ThenBy(a => a.Id)
            .Select(a => a.Code).FirstOrDefault() == district);

    private static async Task<IResult> Grants(string? rdo, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (rdo is not null && !ValidRdoCode().IsMatch(rdo)) return ApiSupport.Invalid("rdo", "Choose a valid RDO.");
        var items = await Active(db, http.UserId(), DateTimeOffset.UtcNow).Where(x => rdo == null || x.RdoCode == rdo)
            .OrderBy(x => x.ExpiresAt).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.SubscriberId, x.CompanyId, x.BranchId, x.RdoCode, x.Categories, x.CanExport, x.ExpiresAt,
                companyName = db.Companies.Where(c => c.SubscriberId == x.SubscriberId && c.Id == x.CompanyId)
                    .Select(c => c.RegisteredName).FirstOrDefault(),
                branchName = db.Branches.Where(b => b.SubscriberId == x.SubscriberId && b.CompanyId == x.CompanyId && b.Id == x.BranchId)
                    .Select(b => b.Name).FirstOrDefault() })
            .ToArrayAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> Read(string category, Guid grantId, Guid subscriberId, Guid companyId, Guid? branchId,
        DateOnly from, DateOnly through, string? rdo, int? page, bool? export, string? activity, string? q, string? format, Guid? documentId,
        string? documentType, string? masterKind,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (!Categories.Contains(category)) return Results.NotFound();
        if (from.Year < 2000 || through < from || through.DayNumber - from.DayNumber > 366 || page is < 1 or > 10000 ||
            rdo is not null && !ValidRdoCode().IsMatch(rdo))
            return ApiSupport.Invalid("scope", "Use an inclusive range of up to one year and valid page and RDO filters.");
        if (activity is not (null or "session" or "access" or "action" or "navigation") || !ApiSupport.Optional(q, 100))
            return ApiSupport.Invalid("activity", "Choose an activity filter and use at most 100 search characters.");
        if (format is not (null or "json" or "xlsx") || documentId.HasValue && (category is not ("documents" or "sales-orders") || export == true))
            return ApiSupport.Invalid("format", "Choose a supported export format or open a single document.");
        if (documentType is not null && (category != "documents" || documentType is not ("SalesInvoice" or "CreditMemo")))
            return ApiSupport.Invalid("documentType", "Choose Sales Invoice or Credit Memo.");
        if (masterKind is not null && (category != "master-data" || !MasterSchema.Definitions.Any(definition => definition.Key == masterKind)))
            return ApiSupport.Invalid("masterKind", "Choose an authorized master record type.");

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = DateTimeOffset.UtcNow;
        var user = http.UserId();
        var grant = await Active(db, user, now).SingleOrDefaultAsync(x => x.Id == grantId, ct);
        if (grant?.RdoCode is not { } district || !grant.Categories.Contains(category) || export == true && !grant.CanExport ||
            (grant.SubscriberId != subscriberId || grant.CompanyId != companyId) ||
            grant.BranchId.HasValue && branchId.HasValue && grant.BranchId != branchId ||
            rdo is not null && district != rdo)
            return Results.NotFound();

        if (!await db.Subscribers.AnyAsync(s => s.Id == subscriberId && s.DevelopmentFixture, ct) ||
            branchId.HasValue && !await db.Branches.AnyAsync(b => b.SubscriberId == subscriberId &&
                b.CompanyId == companyId && b.Id == branchId, ct))
            return Results.NotFound();

        var branch = grant.BranchId ?? branchId;
        if (CompanyCategories.Contains(category) && (branch.HasValue ||
            !await RegisteredRdos(db, subscriberId, companyId, TenantEndpoints.ManilaDate())
                .AnyAsync(x => x.BranchId == null && x.Code == district, ct)))
            return Results.NotFound();

        var orders = category == "sales-orders";
        var docs = db.FiscalDocuments.AsNoTracking().Where(x => x.SubscriberId == subscriberId && x.CompanyId == companyId &&
            x.DevelopmentFixture && db.Subscribers.Any(s => s.Id == x.SubscriberId && s.DevelopmentFixture) &&
            db.TaxpayerProfiles.Any(t => t.SubscriberId == x.SubscriberId && t.CompanyId == x.CompanyId) &&
            (orders ? x.Type == "SalesOrder" : x.Type == "SalesInvoice" || x.Type == "CreditMemo") && x.Date >= from && x.Date <= through);
        if (branch.HasValue) docs = docs.Where(x => x.BranchId == branch);
        if (documentType is not null) docs = docs.Where(x => x.Type == documentType);
        docs = InDistrict(db, docs, district);

        var currentPage = page ?? 1;
        object? detail = null;
        if (documentId is Guid selected)
        {
            var document = await docs.Include(x => x.Lines).SingleOrDefaultAsync(x => x.Id == selected, ct);
            if (document is null) return Results.NotFound();
            detail = new { document.Type, document.Number, document.Date, document.CustomerName, document.Currency,
                totals = DocumentDtos.Totals(document), lines = document.Lines.OrderBy(x => x.Position).Select(line => new
                {
                    line.Position, line.Description, quantity = DocumentRules.Money(line.Quantity), unitPrice = DocumentRules.Money(line.UnitPrice),
                    discount = DocumentRules.Money(line.CommercialDiscount + line.StatutoryDiscount), vat = DocumentRules.Money(line.Vat),
                    total = DocumentRules.Money(line.Total)
                }) };
        }
        var result = category switch
        {
            "documents" or "sales-orders" when detail is not null => new Batch(new[] { detail }, false),
            "company" => await CompanyPage(db, subscriberId, companyId, branch, district, through, currentPage, ct),
            "audit" => await AuditPage(db, subscriberId, companyId, branch, district, from, through,
                activity, q?.Trim(), currentPage, ct),
            "master-data" or "users" or "connections" or "templates" or "delivery" or "numbering" or "authorizations" =>
                await ModulePage(db, category, subscriberId, companyId, branch, district, through, docs, masterKind, currentPage, ct),
            _ => await ReadPage(db, category, docs, currentPage, ct),
        };
        db.Add(new RegulatorReadAudit { GrantId = grant.Id, UserId = user, SubscriberId = subscriberId, CompanyId = companyId,
            BranchId = branch, RdoCode = district, Category = category, From = from, Through = through, Page = currentPage,
            Count = result.Items.Length, Export = export == true, At = now });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var response = new { mode = "DevelopmentFixture", category, page = currentPage, result.HasMore,
            scope = new { grantId, subscriberId, companyId, branchId = branch, rdoCode = district, from, through, activity, q },
            result.Items };
        if (export == true && format == "xlsx") return Excel(result, category, currentPage);
        return export == true
            ? Results.File(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(response, DocumentRules.Json),
                "application/json", $"efiscal-regulator-{category}-page-{currentPage}.json")
            : Results.Ok(response);
    }

    internal static IResult Excel(Batch result, string category, int? page)
    {
        var items = System.Text.Json.JsonSerializer.SerializeToElement(result.Items, DocumentRules.Json);
        if (category == "company-audit") return CompanyAuditDescription.Excel(items, page);
        var columns = items.GetArrayLength() == 0 ? [] : items[0].EnumerateObject().Select(x => x.Name).ToArray();
        List<string[]> table = [columns.Length == 0 ? ["No records"] : columns];
        foreach (var item in items.EnumerateArray())
            table.Add(columns.Select(key => item.GetProperty(key).ToString()).ToArray());
        return Results.File(MasterSpreadsheet.Write(table, "xlsx", "Report"), MasterSpreadsheet.ExcelMediaType,
            page.HasValue ? $"efiscal-{category}-page-{page}.xlsx" : $"efiscal-{category}.xlsx");
    }

    internal static void MapCompanyAudit(this WebApplication app)
    {
        app.MapGet("/api/workspace/{subscriber:guid}/companies/{company:guid}/reports/audit",
            async (Guid subscriber, Guid company, DateOnly from, DateOnly through, Guid? branch, string? activity, string? q, int? page, bool? export, bool? all, bool? summary,
                HttpContext http, EfiscalDbContext db, CancellationToken ct) =>
            {
                var access = await TenantAccess.ResolveAsync(db, http, subscriber, "Reports.View", ct, existingRecords: true);
                if (access is null || !await TenantAccess.Companies(db, subscriber, http.UserId(), access).AnyAsync(x => x.Id == company, ct) ||
                    export == true && !access.Grants.Contains("Documents.Export") ||
                    branch.HasValue && !await db.Branches.AnyAsync(row => row.SubscriberId == subscriber &&
                        row.CompanyId == company && row.Id == branch, ct)) return TenantAccess.Missing();
                if (from.Year < 2000 || through < from || through.DayNumber - from.DayNumber > 366 || page is < 1 or > 10000 ||
                    activity is not (null or "session" or "access" or "action" or "navigation") || !ApiSupport.Optional(q, 120))
                    return ApiSupport.Invalid("scope", "Select up to one year and supported audit filters.");
                var fullExport = export == true && all == true;
                var result = await AuditPage(db, subscriber, company, branch, null, from, through, activity, (q ?? "").Trim(),
                    fullExport ? 1 : page ?? 1, ct, fullExport ? 1000 : PageSize, access.Grants.ToArray(), summary == true && export != true);
                if (fullExport && result.HasMore)
                    return ApiSupport.Invalid("export", "Narrow your audit filters to 1,000 events or fewer.");
                if (export != true) return Results.Ok(result);
                var file = Excel(result, "company-audit", fullExport ? null : page ?? 1);
                db.SecurityAudits.Add(new SecurityAudit
                {
                    Action = "Reports.Exported.company-audit", ActorId = http.UserId(), SubscriberId = subscriber, CompanyId = company,
                    At = DateTimeOffset.UtcNow, Endpoint = $"/reports/company-audit/{from:yyyy-MM-dd}/{through:yyyy-MM-dd}",
                    Method = "XLSX", StatusCode = 200
                });
                await db.SaveChangesAsync(ct);
                return file;
            }).RequireAuthorization("customer").AddEndpointFilter(ApiSupport.Protect)
            .WithMetadata(new CompanyActivity.TransientOperation());
    }

    private static Task<Batch> ReadPage(EfiscalDbContext db, string category, IQueryable<FiscalDocument> docs, int page, CancellationToken ct)
    {
        return category switch
        {
            "documents" or "sales-orders" => Page(docs.OrderByDescending(x => x.Date).ThenBy(x => x.Id)
                .Select(x => new { x.Id, x.Type, x.Number, x.Date, x.BranchId, x.Currency, x.Vat, x.Total }), page, ct),
            "tax-summary" => Page(docs.GroupBy(x => new { x.Currency, x.Type }).OrderBy(x => x.Key.Currency).ThenBy(x => x.Key.Type)
                .Select(x => new { x.Key.Currency, x.Key.Type, count = x.Count(), vatableSales = x.Sum(d => d.VatableSales),
                    exemptSales = x.Sum(d => d.ExemptSales), zeroRatedSales = x.Sum(d => d.ZeroRatedSales),
                    nonVatSales = x.Sum(d => d.NonVatSales), vat = x.Sum(d => d.Vat), total = x.Sum(d => d.Total) }), page, ct),
            "reconciliation" => Page(db.ReconciliationChecks.AsNoTracking().Where(x => x.DocumentId != null &&
                    docs.Any(d => d.SubscriberId == x.SubscriberId && d.CompanyId == x.CompanyId && d.Id == x.DocumentId))
                .OrderByDescending(x => x.At).ThenBy(x => x.Id).Select(x => new { x.DocumentId, x.Status, x.Coverage,
                    x.Completeness, x.Currency, x.ExpectedTotal, x.ActualTotal, x.At }), page, ct),
            "structured" => Page(db.ReportingPreparations.AsNoTracking().Where(x =>
                    x.SchemaVersion == CanonicalInvoices.Version &&
                    docs.Any(d => d.SubscriberId == x.SubscriberId && d.CompanyId == x.CompanyId && d.Id == x.DocumentId))
                .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
                .Select(x => new { x.DocumentId, x.SchemaVersion, x.Sha256, x.Content }), page, ct),
            "reporting" => Page(db.Set<ReportingOperation>().AsNoTracking().Where(x =>
                    docs.Any(d => d.SubscriberId == x.SubscriberId && d.CompanyId == x.CompanyId && d.Id == x.DocumentId))
                .OrderByDescending(x => x.At).ThenBy(x => x.Id).Select(x => new { x.DocumentId, x.Mode, x.State, x.SchemaVersion, x.At,
                    governmentStatus = "NotSubmitted" }), page, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };
    }

    internal static async Task<Batch> AuditPage(EfiscalDbContext db, Guid subscriber, Guid company, Guid? branch, string? district,
        DateOnly fromDate, DateOnly through, string? activity, string? search, int page, CancellationToken ct, int pageSize = PageSize,
        string[]? grants = null, bool summary = false)
    {
        var allowedTypes = grants is null ? DocumentRules.Types : DocumentRules.Types.Where(x => grants.Contains(DocumentRules.Permission(x, false))).ToArray();
        var allowedMaster = grants is null ? [] : MasterSchema.Definitions.Where(x => grants.Contains(x.Read)).Select(x => x.Key).ToArray();
        var canReadSettings = grants?.Contains(Permissions.CompanyManage) == true;
        var documents = db.FiscalDocuments.Where(x => x.SubscriberId == subscriber && x.CompanyId == company &&
            allowedTypes.Contains(x.Type) && (district == null || x.DevelopmentFixture));
        var master = db.MasterRecords.Where(x => x.SubscriberId == subscriber && x.CompanyId == company && allowedMaster.Contains(x.Kind));
        var rows = from entry in db.SecurityAudits.AsNoTracking()
                   where entry.SubscriberId == subscriber && entry.BusinessDate >= fromDate && entry.BusinessDate <= through
                   let document = documents.FirstOrDefault(d => d.Id == entry.TargetId)
                   let record = master.FirstOrDefault(r => r.Id == entry.TargetId)
                   where entry.CompanyId == company || entry.CompanyId == null && (document != null || record != null || entry.TargetId == company)
                   let scopedBranch = entry.BranchId ?? (document == null ? null : (Guid?)document.BranchId)
                   where !branch.HasValue || scopedBranch == branch
                   let rdo = db.RdoAssignments.Where(a => a.SubscriberId == subscriber && a.CompanyId == company &&
                        (a.BranchId == null || a.BranchId == scopedBranch) && a.EffectiveFrom <= entry.BusinessDate &&
                        (a.EffectiveUntil == null || a.EffectiveUntil > entry.BusinessDate))
                        .OrderByDescending(a => a.BranchId.HasValue).ThenByDescending(a => a.EffectiveFrom).ThenBy(a => a.Id)
                        .Select(a => a.Code).FirstOrDefault()
                   where district == null || rdo == district
                   join user in db.Users.AsNoTracking() on entry.ActorId equals (Guid?)user.Id into actors
                   from user in actors.DefaultIfEmpty()
                   let actor = user == null ? "System" : user.Kind == IdentityKind.Customer ? user.FullName : "Platform administrator"
                   let kind = entry.Action == "UserSignedIn" || entry.Action == "UserSignedOut" ? "session" :
                        entry.Action == "CompanyTabVisited" ? "navigation" :
                        entry.Action == "CompanyRecordAccessed" || entry.Action == "CompanyContextSelected" ||
                        entry.Action.EndsWith(".Viewed") || entry.Action.EndsWith(".Opened") ? "access" : "action"
                   let branchName = db.Branches.Where(b => b.SubscriberId == subscriber && b.CompanyId == company && b.Id == scopedBranch)
                        .Select(b => b.Name).FirstOrDefault()
                   let documentNumber = document == null || district != null && document.Type == "SalesOrder" ? null : document.Number
                   let revision = record == null ? null : db.MasterRevisions.Where(r => r.SubscriberId == subscriber &&
                       r.CompanyId == company && r.RecordId == record.Id && r.ActorId == entry.ActorId && r.At <= entry.At &&
                       entry.Action == "MasterData." + record.Kind + "." + r.Action)
                       .OrderByDescending(r => r.Revision).FirstOrDefault()
                   let prior = revision == null ? null : db.MasterRevisions.FirstOrDefault(r => r.SubscriberId == subscriber &&
                       r.CompanyId == company && r.RecordId == revision.RecordId && r.Revision == revision.Revision - 1)
                   where (activity == null || kind == activity)
                   select new { entry.Id, entry.At, entry.BusinessDate, actor, actorId = user != null && user.Kind == IdentityKind.Customer ? entry.ActorId : null, kind, entry.Action, branch = branchName,
                        entry.Method, entry.Endpoint, entry.StatusCode, documentNumber,
                        settingChanges = canReadSettings ? entry.SettingChanges : null,
                        recordCode = record == null ? null : record.Code,
                        recordName = record == null ? null : revision == null ? record.Name : revision.Name,
                        recordKind = record == null ? null : record.Kind,
                        previousName = prior == null ? null : prior.Name, previousActive = prior == null ? (bool?)null : prior.Active,
                        updatedActive = revision == null ? (bool?)null : revision.Active,
                        previousData = prior == null ? (System.Text.Json.JsonElement?)null : prior.Data,
                        updatedData = revision == null ? (System.Text.Json.JsonElement?)null : revision.Data,
                        documentDate = document == null || district != null && document.Type == "SalesOrder" ? null : (DateOnly?)document.Date,
                        documentType = document == null || district != null && document.Type == "SalesOrder" ? null : document.Type,
                        documentId = document == null || district != null && document.Type == "SalesOrder" ? null : (Guid?)document.Id };
        if (!string.IsNullOrEmpty(search))
        {
            var term = search.ToUpperInvariant();
            rows = rows.Where(x => x.actor.ToUpper().Contains(term) || x.Action.ToUpper().Contains(term) ||
                x.Endpoint != null && x.Endpoint.ToUpper().Contains(term) || x.actorId != null && x.actorId.ToString()!.ToUpper().Contains(term) ||
                x.documentNumber != null && x.documentNumber.ToUpper().Contains(term) ||
                x.recordCode != null && x.recordCode.ToUpper().Contains(term) || x.recordName != null && x.recordName.ToUpper().Contains(term));
        }
        if (summary)
        {
            var counts = await rows.GroupBy(x => new { Month = x.BusinessDate.Year * 100 + x.BusinessDate.Month, x.kind })
                .OrderBy(x => x.Key.Month).ThenBy(x => x.Key.kind)
                .Select(x => new { x.Key.Month, x.Key.kind, count = x.LongCount() }).ToArrayAsync(ct);
            return new Batch(counts, false);
        }
        var ordered = rows.OrderByDescending(x => x.At).ThenByDescending(x => x.Id);
        if (grants is null)
            return await Page(ordered.Select(x => new { x.Id, x.At, x.actor, x.actorId, x.kind, x.Action, x.branch, x.Method, x.Endpoint, x.StatusCode,
                x.documentNumber, x.documentDate, x.documentType, x.documentId }), page, ct, pageSize);
        var companyName = await db.Companies.Where(x => x.SubscriberId == subscriber && x.Id == company)
            .Select(x => x.RegisteredName).SingleAsync(ct);
        var entries = await ordered.Skip((page - 1) * pageSize).Take(pageSize + 1).ToArrayAsync(ct);
        return new(entries.Take(pageSize).Select(x =>
        {
            var view = CompanyAuditDescription.Describe(x.Action, x.Endpoint, x.recordKind, x.recordCode, x.recordName, x.documentType, x.documentNumber);
            var changes = (x.settingChanges is { } details ?
                System.Text.Json.JsonSerializer.Deserialize<CompanyAuditDescription.Change[]>(details) : null) ??
                CompanyAuditDescription.Changes(x.recordKind, x.previousName, x.recordName, x.previousActive, x.updatedActive,
                    x.previousData, x.updatedData);
            return new { x.Id, x.At, x.actor, x.actorId, x.kind, x.Action, x.branch, x.Method, x.Endpoint, x.StatusCode,
                x.documentNumber, x.documentDate, x.documentType, x.documentId, company = companyName, view.Module, view.Description,
                view.RecordType, view.Record, changes, result = x.StatusCode is >= 400 ? "Failed" : "Succeeded" };
        }).ToArray(), entries.Length > pageSize);
    }

    private static async Task<Batch> CompanyPage(EfiscalDbContext db, Guid subscriber, Guid company, Guid? branch,
        string district, DateOnly through, int page, CancellationToken ct)
    {
        var taxpayer = await db.TaxpayerProfiles.AsNoTracking()
            .SingleAsync(x => x.SubscriberId == subscriber && x.CompanyId == company, ct);
        var companyName = await db.Companies.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.Id == company)
            .Select(x => x.RegisteredName).SingleAsync(ct);
        var assignments = RegisteredRdos(db, subscriber, company, through);
        var branches = db.Branches.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company &&
            (!branch.HasValue || x.Id == branch)).Select(b => new
            {
                b.Id, b.Code, b.Name,
                rdo = assignments.Where(a => a.BranchId == b.Id || a.BranchId == null)
                    .OrderByDescending(a => a.BranchId.HasValue).ThenByDescending(a => a.EffectiveFrom).ThenBy(a => a.Id)
                    .Select(a => a.Code).FirstOrDefault()
            });
        return await Page(branches.Where(b => b.rdo == district).OrderBy(b => b.Code).ThenBy(b => b.Id)
            .Select(b => new { company = companyName, taxpayer.Tin, taxpayer.VatStatus, branch = b.Name, branchCode = b.Code, b.rdo }), page, ct);
    }

    private static async Task<Batch> Page<T>(IQueryable<T> rows, int page, CancellationToken ct, int pageSize = PageSize)
    {
        var items = await rows.Skip((page - 1) * pageSize).Take(pageSize + 1).ToArrayAsync(ct);
        return new(items[..Math.Min(items.Length, pageSize)], items.Length > pageSize);
    }

    [GeneratedRegex(@"\A[0-9]{3}[A-Z]?\z")]
    private static partial Regex ValidRdoCode();
}
