using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Identity;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Tenants;

internal static class CompanyActivity
{
    internal sealed class TransientOperation;

    internal static async Task RecordRequest(HttpContext http, object? result)
    {
        var endpoint = http.GetEndpoint() as RouteEndpoint;
        var route = endpoint?.RoutePattern.RawText;
        var status = (result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status200OK;
        if (status is < 200 or >= 300 || http.User.FindFirst("identity_kind")?.Value != nameof(IdentityKind.Customer) ||
            route?.StartsWith("/api/workspace/", StringComparison.Ordinal) != true || endpoint!.Metadata.GetMetadata<TransientOperation>() is not null ||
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
            db.SecurityAudits.Add(new SecurityAudit
            {
                Action = HttpMethods.IsGet(http.Request.Method) ? "CompanyRecordAccessed" : "CompanyActionCompleted",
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

    internal static async Task AddIdentityEvents(EfiscalDbContext db, HttpContext http, Guid userId, string action, CancellationToken ct)
    {
        var development = http.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
        var files = await (from member in db.SubscriberMemberships
            join account in db.Subscribers on member.SubscriberId equals account.Id
            join company in db.Companies on member.SubscriberId equals company.SubscriberId
            where member.UserId == userId && (development || !account.DevelopmentFixture) &&
                account.Status != CommercialStatus.PendingPayment && (member.RoleId == Permissions.Owner ||
                    db.CompanyMemberships.Any(m => m.UserId == userId && m.SubscriberId == account.Id &&
                        m.CompanyId == company.Id && m.SuspendedAt == null))
            select new { SubscriberId = account.Id, CompanyId = company.Id }).ToArrayAsync(ct);
        var now = DateTimeOffset.UtcNow;
        db.SecurityAudits.AddRange(files.Select(x => new SecurityAudit
        {
            Action = action, ActorId = userId, SubscriberId = x.SubscriberId, CompanyId = x.CompanyId, At = now,
        }));
    }

    private static bool RouteId(HttpContext http, string name, string alternate, out Guid id) =>
        Guid.TryParse((http.Request.RouteValues[name] ?? http.Request.RouteValues[alternate])?.ToString(), out id);
}
