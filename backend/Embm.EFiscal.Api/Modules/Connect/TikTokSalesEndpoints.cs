using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.Connect.ConnectorRules;

namespace Embm.EFiscal.Api.Modules.Connect;

internal static partial class ClientConnectEndpoints
{
    private static void MapTikTokSandbox(RouteGroupBuilder connectors)
    {
        connectors.MapGet("/tiktok/sales", TikTokSales).AddEndpointFilter(Access(Manage));
        connectors.MapPost("/tiktok/sync/{shopId}", TikTokSync).AddEndpointFilter(Access(Manage)).RequireRateLimiting("connector-operation");
    }

    private static async Task<IResult> TikTokSales(Guid subscriber, Guid company, DateOnly? from, DateOnly? through,
        HttpContext http, EfiscalDbContext db, TikTokSandboxClient client, IConfiguration configuration, CancellationToken ct)
    {
        if (!MockAccess(http) || !await IntegrationRequests.Allowed(db, subscriber, company, "tiktok", ct)) return TenantAccess.Missing();
        var shops = client.Shops(subscriber, company);
        if (shops.Length == 0) return Results.Ok(new { enabled = false });
        var (start, end) = SandboxSalesDates(from, through);
        var lastSync = await db.ExternalConnections.Where(link => link.SubscriberId == subscriber && link.CompanyId == company &&
            link.ExternalAccountId == "TikTokSandbox" && link.Version.Connector.Code == "tiktok")
            .ToDictionaryAsync(link => link.ExternalResourceId, link => link.LastSuccessfulTest, ct);
        var orders = await Sources(db, subscriber, company).Where(row => row.Connection.Version.Connector.Code == "tiktok" &&
            row.Date >= start && row.Date <= end).OrderByDescending(row => row.Date).ThenBy(row => row.Id).Take(5001).ToArrayAsync(ct);
        if (orders.Length > 5000) return ApiSupport.Invalid("dates", "Choose a shorter date range for this sales report.");
        var observations = await SourceObservations.Latest(db, subscriber, company, orders.Select(row => row.Id).ToArray(), ct);
        var rows = orders.Select(row => new { source = row, order = SourceObservations.Current(row, observations.GetValueOrDefault(row.Id)) })
            .Where(row => row.order?.TikTok is not null).ToArray();
        return Results.Ok(new { enabled = true, autoSyncMinutes = TikTokSalesWorker.IntervalMinutes(configuration),
            from = start, through = end, totalOrders = rows.Length,
            shops = shops.Select(shop =>
            {
                var ordersForShop = rows.Where(row => row.source.Connection.ExternalResourceId == shop.Id).ToArray();
                var paid = ordersForShop.Where(row => row.order!.TikTok!.PaidAt > 0 && !row.order.Cancelled).ToArray();
                var refundCount = ordersForShop.Sum(row => row.order!.TikTok!.Refunds.Count(refund => TikTokSalesSync.CompleteRefund(refund.Status)));
                return new { shop.Id, shop.Name, lastSyncedAt = lastSync.GetValueOrDefault(shop.Id),
                    orders = ordersForShop.Length, paidOrders = paid.Length,
                    paidOrderValue = paid.Sum(row => row.order!.Total ?? 0m), completedRefunds = refundCount };
            }),
            items = rows.Take(250).Select(row => new { id = row.source.Id, shopId = row.source.Connection.ExternalResourceId,
                shop = row.source.Connection.ExternalResourceName, orderId = row.order!.Id, row.source.Date, row.order.Status, row.order.Total,
                refunds = row.order.TikTok!.Refunds.Select(refund => new { refund.Id, refund.Status }) }) });
    }

    private static async Task<IResult> TikTokSync(Guid subscriber, Guid company, string shopId, DateOnly? from, DateOnly? through,
        HttpContext http, EfiscalDbContext db, TikTokSandboxClient client, TikTokSalesSync sync, CancellationToken ct)
    {
        if (!MockAccess(http) || client.Shops(subscriber, company).SingleOrDefault(shop => shop.Id == shopId) is not { } shop)
            return TenantAccess.Missing();
        var (start, end) = SandboxSalesDates(from, through);
        try
        {
            var result = await sync.Run(subscriber, company, shop, start, end, http.UserId(),
                async token => await CompanyAccess(db, http, subscriber, company, Manage, token) is not null && MockAccess(http), ct);
            return result is null ? TenantAccess.Missing() : Results.Ok(result);
        }
        catch (TikTokReadException error) { return ApiSupport.Problem(502, error.Message); }
    }

    private static (DateOnly, DateOnly) SandboxSalesDates(DateOnly? from, DateOnly? through, int maxDays = 31)
    {
        var today = TenantEndpoints.ManilaDate();
        var end = through ?? today;
        Require(end.Year >= 2020 && end <= today, "Choose a valid end date through today.");
        var start = from ?? end.AddDays(-6);
        Require(start.Year >= 2020 && end >= start && end <= today && end.DayNumber - start.DayNumber < maxDays,
            $"Choose an inclusive date range of up to {maxDays} days ending today or earlier.");
        return (start, end);
    }
}
