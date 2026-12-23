using Embm.EFiscal.Api.Modules.Identity;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Infrastructure;

internal static class VendorMonitoring
{
    internal static void MapVendorMonitoring(this WebApplication app)
    {
        var group = app.MapGroup("/api/vendor/monitoring").RequireAuthorization("vendor")
            .AddEndpointFilter(ApiSupport.Protect).WithTags("Platform monitoring");
        group.MapGet("/overview", Overview);
        group.MapGet("/activity", Activity);
        group.MapGet("/subscribers", Subscribers);
        group.MapGet("/companies", Companies);
        group.MapGet("/security", Security);
        group.MapPost("/navigation", RecordNavigation);
    }

    private sealed record Navigation(string? Section);
    private static readonly HashSet<string> VendorSections =
    [
        "dashboard", "connection-requests", "integration-requests", "companies", "client-users", "subscribers", "credits", "connectors",
        "connectors/api-sandbox", "connectors/mapping-templates", "connectors/monitor", "bir-access", "fiscal-defaults",
        "system", "security", "platform", "official-email", "access", "accreditation", "bir-connector",
        "taxpayer-review", "regulatory-schemas", "subscriptions"
    ];

    private static async Task<IResult> RecordNavigation(Navigation input, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (input.Section is null || !VendorSections.Contains(input.Section))
            return ApiSupport.Invalid("section", "Choose a vendor workspace section.");
        db.SecurityAudits.Add(new SecurityAudit
        {
            Action = "VendorTabVisited", ActorId = http.UserId(), At = DateTimeOffset.UtcNow,
            Endpoint = "/portal/admin/" + input.Section, Method = "NAVIGATE",
        });
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Activity(int? days, EfiscalDbContext db, IWebHostEnvironment environment, CancellationToken ct)
    {
        var length = days ?? 30;
        if (length is not (7 or 30 or 90)) return ApiSupport.Invalid("days", "Choose 7, 30 or 90 days.");
        var offset = TimeSpan.FromHours(8);
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(offset).DateTime);
        var first = today.AddDays(1 - length);
        var start = new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), offset).ToUniversalTime();
        var end = start.AddDays(length);
        var fixture = environment.IsDevelopment();
        var subscribers = db.Subscribers.AsNoTracking().Where(x => x.DevelopmentFixture == fixture);
        var accounts = await Counts(subscribers.Select(x => x.CreatedAt), start, end, ct);
        var companies = await Counts(db.Companies.Where(x => subscribers.Any(s => s.Id == x.SubscriberId)).Select(x => x.CreatedAt), start, end, ct);
        var requests = await Counts(db.Set<Modules.Tenants.ConnectionRequest>().Where(x => x.DevelopmentFixture == fixture)
            .Select(x => x.CreatedAt), start, end, ct);
        return Results.Ok(Enumerable.Range(0, length).Select(first.AddDays).Select(date => new
        {
            date, accounts = accounts.GetValueOrDefault(date), companies = companies.GetValueOrDefault(date),
            requests = requests.GetValueOrDefault(date)
        }));
    }

    private static Task<Dictionary<DateOnly, long>> Counts(IQueryable<DateTimeOffset> timestamps,
        DateTimeOffset start, DateTimeOffset end, CancellationToken ct) =>
        timestamps.Where(x => x >= start && x < end).GroupBy(at => DateOnly.FromDateTime(at.UtcDateTime.AddHours(8)))
            .Select(g => new { date = g.Key, count = g.LongCount() }).ToDictionaryAsync(x => x.date, x => x.count, ct);

    private static async Task<IResult> Overview(EfiscalDbContext db, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        return Results.Ok(new
        {
            subscribers = await db.Subscribers.CountAsync(ct),
            companies = await db.Companies.CountAsync(ct),
            subscriptions = await db.SubscriberSubscriptions.CountAsync(ct),
            paymentAttempts = await db.CheckoutOrders.CountAsync(ct),
            availableCredits = await db.CreditLots.Where(x => x.EffectiveAt <= now && (x.ExpiresAt == null || x.ExpiresAt > now))
                .SumAsync(x => (long)(x.Remaining - x.Reserved), ct),
            creditsUsed = await db.CreditLedgerEntries.Where(x => x.EventType == "Consumption")
                .SumAsync(x => (long)x.Quantity, ct),
            connectionHealth = await db.ExternalConnections.GroupBy(x => x.Status).OrderBy(x => x.Key)
                .Select(x => new { status = x.Key, count = x.Count() }).ToArrayAsync(ct)
        });
    }

    private static async Task<IResult> Subscribers(string? q, int? page, EfiscalDbContext db, CancellationToken ct)
    {
        if (q?.Length > 120) return ApiSupport.Invalid("q", "Use at most 120 characters.");
        var search = (q ?? "").Trim().ToUpperInvariant();
        var number = PageNumber(page);
        var items = await db.Subscribers.AsNoTracking().Where(x => x.Name.ToUpper().Contains(search))
            .OrderBy(x => x.Name).ThenBy(x => x.Id).Skip((number - 1) * 25).Take(26)
            .Select(x => new { x.Id, x.Name, x.PlanId, status = x.Status.ToString(), x.CreatedAt }).ToArrayAsync(ct);
        return Results.Ok(Page(items, number));
    }

    private static async Task<IResult> Companies(string? q, int? page, bool? deleted, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (q?.Length > 120) return ApiSupport.Invalid("q", "Use at most 120 characters.");
        if (deleted == true && !await db.VendorConnectorGrants.AnyAsync(x =>
            x.UserId == http.UserId() && x.Permission == TenantEndpoints.OnboardClients, ct))
            return ApiSupport.Problem(403, "Company onboarding permission is required.");
        var search = (q ?? "").Trim().ToUpperInvariant();
        var number = PageNumber(page);
        var development = http.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
        var items = await (from company in db.Companies.AsNoTracking()
                           join subscriber in db.Subscribers on company.SubscriberId equals subscriber.Id
                           where (company.ArchivedAt != null) == (deleted == true) &&
                               (deleted != true || subscriber.DevelopmentFixture == development) &&
                               (company.RegisteredName.ToUpper().Contains(search) || company.Code.ToUpper().Contains(search))
                           orderby company.RegisteredName, company.Id
                           select new { company.Id, company.SubscriberId, company.Code, name = company.RegisteredName,
                               subscriberName = subscriber.Name, status = company.ConfigurationStatus.ToString(),
                               subscriber.DevelopmentFixture }).Skip((number - 1) * 25).Take(26).ToArrayAsync(ct);
        return Results.Ok(Page(items, number));
    }

    private static async Task<IResult> Security(string? q, int? page, DateOnly? from, DateOnly? through, Guid? companyId,
        HttpContext http, EfiscalDbContext db, IWebHostEnvironment environment, CancellationToken ct)
    {
        if (q?.Length > 120) return ApiSupport.Invalid("q", "Use at most 120 characters.");
        if (from > through) return ApiSupport.Invalid("through", "The end date must be on or after the start date.");
        var startDate = from;
        var search = (q ?? "").Trim().ToUpperInvariant();
        var id = Guid.TryParse(q, out var parsed) ? (Guid?)parsed : null;
        var number = PageNumber(page);
        var fixture = environment.IsDevelopment();
        var grants = await db.VendorConnectorGrants.Where(x => x.UserId == http.UserId()).Select(x => x.Permission).ToArrayAsync(ct);
        var onboarding = grants.Contains(TenantEndpoints.OnboardClients);
        var manageAccess = grants.Contains("Access.ManageDevelopmentUsers");
        var regulator = grants.Contains("Regulator.ManageDevelopmentAccess");
        var users = db.Users.AsNoTracking();
        var accounts = db.Subscribers.AsNoTracking().Where(x => x.DevelopmentFixture == fixture);
        var items = await (from entry in db.SecurityAudits.AsNoTracking()
                           join actor in users on entry.ActorId equals actor.Id into actors
                           from actor in actors.DefaultIfEmpty()
                           join target in users on entry.TargetId equals target.Id into targets
                           from target in targets.DefaultIfEmpty()
                           join company in db.Companies.AsNoTracking() on entry.CompanyId equals company.Id into companies
                           from company in companies.DefaultIfEmpty()
                           where (entry.SubscriberId == null || accounts.Any(x => x.Id == entry.SubscriberId)) &&
                               (startDate == null || entry.BusinessDate >= startDate) && (through == null || entry.BusinessDate <= through) &&
                               (companyId == null || entry.CompanyId == companyId) &&
                               (
                                   entry.SubscriberId == null && actor != null && actor.Kind == IdentityKind.Vendor &&
                                       actor.DevelopmentFixture == fixture ||
                                   manageAccess && entry.Action.StartsWith("AccessAdministration.") ||
                                   regulator && entry.Action.StartsWith("Regulator.") ||
                                   onboarding && entry.SubscriberId != null && (
                                       entry.Action.StartsWith("CompanyUser.") || entry.Action.StartsWith("CompanyOperator.") ||
                                       entry.Action == "UserSignedIn" || entry.Action == "UserSignedOut" ||
                                       entry.Action == "CompanyTabVisited" || entry.Action == "CompanyContextSelected" ||
                                       entry.Action == "CompanyAccessSuspended" || entry.Action == "CompanyAccessRestored" ||
                                       actor != null && actor.Kind == IdentityKind.Vendor && actor.DevelopmentFixture == fixture)
                               ) &&
                               (search == "" || entry.Action.ToUpper().Contains(search) ||
                                   (entry.Endpoint ?? "").ToUpper().Contains(search) ||
                                   actor != null && actor.FullName.ToUpper().Contains(search) ||
                                   company != null && ((company.RegisteredName ?? "").ToUpper().Contains(search) || company.Code.ToUpper().Contains(search)) ||
                                   id != null && (entry.ActorId == id || entry.TargetId == id || entry.CompanyId == id || entry.SubscriberId == id))
                           orderby entry.Id descending
                           select new
                           {
                               entry.Id, entry.Action, entry.At, entry.ActorId, actorName = actor == null ? null : actor.FullName,
                               entry.TargetId, targetName = target == null ? null : target.FullName, entry.SubscriberId, entry.CompanyId,
                               companyName = company == null ? null : company.RegisteredName, entry.BranchId,
                               entry.Endpoint, entry.Method, entry.StatusCode
                           }).Skip((number - 1) * 25).Take(26).ToArrayAsync(ct);
        return Results.Ok(Page(items, number));
    }

    private static int PageNumber(int? page) => Math.Clamp(page ?? 1, 1, 10000);
    private static object Page<T>(T[] items, int page) => new { items = items.Take(25), page, hasMore = items.Length > 25 };
}
