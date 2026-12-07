using Embm.EFiscal.Api.Modules.Identity;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Infrastructure;

internal static class VendorMonitoring
{
    internal static void MapVendorMonitoring(this WebApplication app)
    {
        var group = app.MapGroup("/api/vendor/monitoring").RequireAuthorization("vendor")
            .AddEndpointFilter(ApiSupport.Protect).WithTags("Platform monitoring");
        group.MapGet("/overview", Overview);
        group.MapGet("/subscribers", Subscribers);
        group.MapGet("/companies", Companies);
        group.MapGet("/security", Security);
    }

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

    private static async Task<IResult> Companies(string? q, int? page, EfiscalDbContext db, CancellationToken ct)
    {
        if (q?.Length > 120) return ApiSupport.Invalid("q", "Use at most 120 characters.");
        var search = (q ?? "").Trim().ToUpperInvariant();
        var number = PageNumber(page);
        var items = await (from company in db.Companies.AsNoTracking()
                           join subscriber in db.Subscribers on company.SubscriberId equals subscriber.Id
                           where company.RegisteredName.ToUpper().Contains(search) || company.Code.ToUpper().Contains(search)
                           orderby company.RegisteredName, company.Id
                           select new { company.Id, company.SubscriberId, company.Code, name = company.RegisteredName,
                               subscriberName = subscriber.Name, status = company.ConfigurationStatus.ToString(),
                               subscriber.DevelopmentFixture }).Skip((number - 1) * 25).Take(26).ToArrayAsync(ct);
        return Results.Ok(Page(items, number));
    }

    private static async Task<IResult> Security(string? q, int? page, EfiscalDbContext db, CancellationToken ct)
    {
        if (q?.Length > 120) return ApiSupport.Invalid("q", "Use at most 120 characters.");
        var search = (q ?? "").Trim().ToUpperInvariant();
        var number = PageNumber(page);
        var items = await db.SecurityAudits.AsNoTracking()
            .Where(x => (x.Action.StartsWith("AccessAdministration.") || x.Action.StartsWith("Regulator.") ||
                x.Action == "IdentityLocked" || x.Action == "SessionRevoked" || x.Action == "PasswordChanged" ||
                x.Action == "PasswordReset" || x.Action == "LocalVendorBootstrapped") && x.Action.ToUpper().Contains(search))
            .OrderByDescending(x => x.Id).Skip((number - 1) * 25).Take(26)
            .Select(x => new { x.Id, x.Action, x.At }).ToArrayAsync(ct);
        return Results.Ok(Page(items, number));
    }

    private static int PageNumber(int? page) => Math.Clamp(page ?? 1, 1, 10000);
    private static object Page<T>(T[] items, int page) => new { items = items.Take(25), page, hasMore = items.Length > 25 };
}
