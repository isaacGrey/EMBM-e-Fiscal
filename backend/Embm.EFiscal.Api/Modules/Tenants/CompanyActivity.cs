using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Identity;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.MasterData;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Tenants;

internal static class CompanyActivity
{
    internal sealed class TransientOperation;
    internal sealed class DetailedMutation;
    internal sealed record ManualWorkspace(Guid SubscriberId, Guid CompanyId);
    private sealed record NavigationInput(string? Section, Guid? DocumentId, Guid? BranchId);
    private static readonly HashSet<string> WorkspaceSections = new(StringComparer.Ordinal)
    {
        "overview", "subscriber", "subscription", "credits", "billing-history", "provider-billing", "company", "company-setup",
        "workstations", "documents", "documents/numbering", "documents/delivery", "master-data", "master-data/calculator", "master-data/withholding-reference",
        "integrations", "integrations/marketplace", "integrations/accountingsuite", "integrations/connections", "integrations/company-files", "integrations/stores",
        "integrations/field-mapping", "integrations/reference-mapping", "integrations/synchronization", "integrations/source-orders", "integrations/history",
        "integrations/reconciliation-settings", "integrations/bir", "reconciliation", "reports", "reports/builder", "reports/audit",
        "taxpayer", "rdo", "delivery", "branches", "team", "roles", "profile", "security", "portability", "continuity", "preservation",
        "reporting", "regulatory-authorizations"
    };

    internal static void MapCompanyNavigation(this WebApplication app) =>
        app.MapPost("/api/workspace/{subscriber:guid}/companies/{company:guid}/activity/navigation", RecordNavigation)
            .RequireAuthorization("customer").AddEndpointFilter(ApiSupport.Protect).WithMetadata(new TransientOperation());

    private static async Task<IResult> RecordNavigation(Guid subscriber, Guid company, NavigationInput input,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        var grant = await TenantAccess.ResolveAsync(db, http, subscriber, Permissions.CompanyView, ct, existingRecords: true);
        if (grant is null || !await TenantAccess.Companies(db, subscriber, http.UserId(), grant).AnyAsync(x => x.Id == company, ct)) return TenantAccess.Missing();
        var section = input.Section;
        if (section is null || section.Length > 64) return ApiSupport.Invalid("section", "Choose a workspace section.");
        var type = DocumentRules.Types.SingleOrDefault(t => section == "documents/" + t || section == "documents/" + t + "/new" || section == "reports/" + t);
        if (type is null && !WorkspaceSections.Contains(section) && !MasterSchema.Definitions.Any(d => section == "master-data/" + d.Key))
            return ApiSupport.Invalid("section", "Choose a workspace section.");
        if (type is not null && !grant.Grants.Contains(DocumentRules.Permission(type, section.EndsWith("/new", StringComparison.Ordinal))))
            return TenantAccess.Missing();
        var branch = input.BranchId;
        if (branch.HasValue && !await db.Branches.AnyAsync(x => x.SubscriberId == subscriber && x.CompanyId == company && x.Id == branch, ct))
            return TenantAccess.Missing();
        if (input.DocumentId is Guid id)
        {
            if (type is null || section != "documents/" + type) return ApiSupport.Invalid("document", "Use a document view for the transaction link.");
            var actual = await db.FiscalDocuments.Where(x => x.SubscriberId == subscriber && x.CompanyId == company && x.Type == type && x.Id == id)
                .Select(x => (Guid?)x.BranchId).SingleOrDefaultAsync(ct);
            if (!actual.HasValue) return TenantAccess.Missing();
            branch = actual;
        }
        db.SecurityAudits.Add(new SecurityAudit
        {
            Action = "CompanyTabVisited", ActorId = http.UserId(), SubscriberId = subscriber, CompanyId = company,
            BranchId = branch, TargetId = input.DocumentId, At = DateTimeOffset.UtcNow, Method = "NAVIGATE", Endpoint = "/portal/client/" + section
        });
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    internal static async Task RecordRequest(HttpContext http, object? result)
    {
        var endpoint = http.GetEndpoint() as RouteEndpoint;
        var route = endpoint?.RoutePattern.RawText;
        var status = (result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status200OK;
        if (status is < 200 or >= 300 and not (400 or 409 or 422) ||
            http.User.FindFirst("identity_kind")?.Value != nameof(IdentityKind.Customer) ||
            route?.StartsWith("/api/workspace/", StringComparison.Ordinal) != true || endpoint!.Metadata.GetMetadata<TransientOperation>() is not null ||
            status < 300 && endpoint.Metadata.GetMetadata<DetailedMutation>() is not null ||
            !RouteId(http, "subscriber", "subscriberId", out var subscriber) ||
            !RouteId(http, "company", "companyId", out var company))
            return;

        // Use an independent context to preserve endpoint state and completed transactions.
        await using var scope = http.RequestServices.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EfiscalDbContext>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var ct = timeout.Token;
        try
        {
            var actor = http.UserId();
            if (await TenantAccess.CompanyAsync(db, http, subscriber, company, Permissions.CompanyView, ct, existingRecords: true) is null)
                return;
            Guid? branch = null;
            Guid? target = null;
            if (RouteId(http, "branch", "branchId", out var branchId) &&
                await db.Branches.AnyAsync(x => x.Id == branchId && x.SubscriberId == subscriber && x.CompanyId == company, ct))
                branch = branchId;
            if (route.Contains("/documents/", StringComparison.Ordinal) &&
                RouteId(http, "documentId", "id", out var documentId))
            {
                var document = await db.FiscalDocuments.Where(x => x.Id == documentId && x.SubscriberId == subscriber && x.CompanyId == company)
                    .Select(x => new { x.Id, x.BranchId }).SingleOrDefaultAsync(ct);
                target = document?.Id;
                branch ??= document?.BranchId;
            }
            var read = HttpMethods.IsGet(http.Request.Method);
            var segments = route.Split('/');
            var area = segments.Length > 6 ? segments[6] : "company";
            if (area == "master-data" && http.Request.RouteValues["kind"] is string entity &&
                MasterSchema.Definitions.Any(x => x.Key == entity))
            {
                if (!read && status < 300) return; // MasterRegistry records successful mutations alongside their revisions.
                if (RouteId(http, "recordId", "id", out var recordId) && await db.MasterRecords.AnyAsync(x =>
                    x.Id == recordId && x.SubscriberId == subscriber && x.CompanyId == company && x.Kind == entity, ct))
                    target = recordId;
                var masterActivity = !read ? "SaveRejected" : target.HasValue ? "Viewed" : http.Request.Query["template"] == "true" ? "DownloadedTemplate" :
                    route.EndsWith("/file", StringComparison.Ordinal) ? "Exported" : "Opened";
                area = "MasterData." + entity + "." + masterActivity;
            }
            else if (area == "documents")
            {
                if (status < 300 && route.EndsWith("/commit", StringComparison.Ordinal)) return;
                var type = http.Request.RouteValues["type"]?.ToString();
                var documentArea = type is not null && DocumentRules.Types.Contains(type) ? "Documents." + type : "Documents";
                var documentAction = route.EndsWith("/pdf", StringComparison.Ordinal) ? "DownloadedPdf" :
                    http.Request.Query["export"] == "true" || route.EndsWith("/xlsx", StringComparison.Ordinal) ? "Exported" :
                    read && target.HasValue ? "Viewed" : read ? "Opened" : status >= 400 ? "ActionRejected" : "Processed";
                area = documentArea + "." + documentAction;
            }
            else if (area == "reports" && route.EndsWith("/accounting", StringComparison.Ordinal) && http.Request.Query.ContainsKey("export"))
                return; // The report records its validated name, dates, and export format.
            else area = (area switch { "connect" => "Integrations", "configuration" => "Settings", "reports" => "Reports",
                "branches" => "Branches", "team" => "Users", _ => "CompanyProfile" }) + (read ? ".Opened" : ".Processed");
            db.SecurityAudits.Add(new SecurityAudit
            {
                Action = area,
                ActorId = actor, SubscriberId = subscriber, CompanyId = company, BranchId = branch, TargetId = target, At = DateTimeOffset.UtcNow,
                Endpoint = route, Method = http.Request.Method, StatusCode = status,
            });
            await db.SaveChangesAsync(ct);
        }
        catch (Exception error) when (error is DbUpdateException or Npgsql.NpgsqlException or OperationCanceledException)
        {
            scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("CompanyActivity")
                .LogWarning("A company activity event could not be recorded.");
        }
    }

    internal static async Task<ManualWorkspace?> AddIdentityEvents(EfiscalDbContext db, HttpContext http, Guid userId, string action, CancellationToken ct)
    {
        var development = http.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
        var files = await (from member in db.SubscriberMemberships
            join account in db.Subscribers on member.SubscriberId equals account.Id
            join company in db.Companies on member.SubscriberId equals company.SubscriberId
            where member.UserId == userId && (development || !account.DevelopmentFixture) &&
                account.Status != CommercialStatus.PendingPayment && (member.RoleId == Permissions.Owner ||
                    db.CompanyMemberships.Any(m => m.UserId == userId && m.SubscriberId == account.Id &&
                        m.CompanyId == company.Id && m.SuspendedAt == null))
            select new { SubscriberId = account.Id, CompanyId = company.Id, account.Billing, account.Status, member.RoleId }).ToArrayAsync(ct);
        var now = DateTimeOffset.UtcNow;
        db.SecurityAudits.AddRange(files.Select(x => new SecurityAudit
        {
            Action = action, ActorId = userId, SubscriberId = x.SubscriberId, CompanyId = x.CompanyId, At = now,
        }));
        if (action != "UserSignedIn" || files is not [var file] || file.Billing != ConnectionRequests.Manual || file.Status != CommercialStatus.Active ||
            !await db.RolePermissions.AnyAsync(x => x.RoleId == file.RoleId && x.PermissionId == Permissions.CompanyView, ct)) return null;
        return new(file.SubscriberId, file.CompanyId);
    }

    private static bool RouteId(HttpContext http, string name, string alternate, out Guid id) =>
        Guid.TryParse((http.Request.RouteValues[name] ?? http.Request.RouteValues[alternate])?.ToString(), out id);
}
