using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.Connect.ConnectorRules;

namespace Embm.EFiscal.Api.Modules.Connect;

internal static partial class ClientConnectEndpoints
{
    private static void MapShopeeSandbox(RouteGroupBuilder connectors)
    {
        connectors.MapGet("/shopee/sales", ShopeeSales).AddEndpointFilter(Access(Manage));
        connectors.MapPost("/shopee/sync/{shopId}", ShopeeSync).AddEndpointFilter(Access(Manage)).RequireRateLimiting("connector-operation");
    }

    private static ShopeeShop[] ShopeeShops(ShopeeSandboxClient client, Guid subscriber, Guid company) =>
        client.Bindings().Where(binding => binding.Subscriber == subscriber && binding.Company == company)
            .Select(binding => binding.Shop).ToArray();

    private static async Task<IResult> ShopeeSales(Guid subscriber, Guid company, DateOnly? from, DateOnly? through,
        HttpContext http, EfiscalDbContext db, ShopeeSandboxClient client, MarketplaceSalesStore store, IConfiguration configuration, CancellationToken ct)
    {
        if (!MockAccess(http) || !await IntegrationRequests.Allowed(db, subscriber, company, "shopee", ct)) return TenantAccess.Missing();
        var shops = ShopeeShops(client, subscriber, company);
        if (shops.Length == 0 || await store.ActiveVersion("shopee", ct) is null) return Results.Ok(new { enabled = false });
        var (start, end) = SandboxSalesDates(from, through);
        var ids = shops.Select(shop => shop.Id).ToArray();
        var links = db.ExternalConnections.Where(link => link.SubscriberId == subscriber && link.CompanyId == company &&
            link.ExternalAccountId == ShopeeSandboxClient.Account && link.Version.Connector.Code == "shopee" && ids.Contains(link.ExternalResourceId));
        var lastSync = await links.ToDictionaryAsync(link => link.ExternalResourceId, link => link.LastSuccessfulTest, ct);
        var sources = Sources(db, subscriber, company).Where(row => links.Any(link => link.Id == row.ConnectionId));
        var orders = await sources.Where(row =>
            row.Date >= start && row.Date <= end).OrderByDescending(row => row.Date).ThenBy(row => row.Id).Take(5001).ToArrayAsync(ct);
        if (orders.Length > 5000) return ApiSupport.Invalid("dates", "Choose a shorter date range for this sales report.");
        var refundObservations = db.SourceOrderObservations.AsNoTracking().Where(row => row.SubscriberId == subscriber && row.CompanyId == company &&
            EF.Functions.JsonExists(row.Snapshot.GetProperty("shopee"), "refunds"));
        var refundedOrders = await sources.Where(row => EF.Functions.JsonExists(row.Data.GetProperty("shopee"), "refunds") ||
            refundObservations.Any(observation => observation.SourceOrderId == row.Id)).Take(5001).ToArrayAsync(ct);
        if (refundedOrders.Length > 5000) return ApiSupport.Invalid("refunds", "This company exceeds the sandbox refund report limit.");
        var observations = await SourceObservations.Latest(db, subscriber, company,
            orders.Concat(refundedOrders).Select(row => row.Id).Distinct().ToArray(), ct);
        var rows = orders.Select(row => new { source = row, order = SourceObservations.Current(row, observations.GetValueOrDefault(row.Id)) })
            .Where(row => row.order?.Shopee is not null).ToArray();
        var manila = TimeSpan.FromHours(8);
        var since = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), manila).ToUnixTimeSeconds();
        var until = new DateTimeOffset(end.AddDays(1).ToDateTime(TimeOnly.MinValue), manila).ToUnixTimeSeconds();
        var refunds = refundedOrders.SelectMany(row =>
            (SourceObservations.Current(row, observations.GetValueOrDefault(row.Id))?.Shopee?.Refunds ?? [])
            .Where(refund => refund.UpdatedAt >= since && refund.UpdatedAt < until)
            .Select(refund => new { sourceOrderId = row.Id, shopId = row.Connection.ExternalResourceId, orderId = row.ExternalOrderId,
                returnId = refund.Id, refund.Status, refund.Amount, refund.Paid, refund.UpdatedAt,
                invoiceReference = ShopeeCreditMemos.InvoiceReference(row.Connection.ExternalResourceId, row.ExternalOrderId) }))
            .OrderByDescending(refund => refund.UpdatedAt).ThenBy(refund => refund.returnId).ToArray();
        return Results.Ok(new { enabled = true, autoSyncMinutes = ShopeeSalesWorker.IntervalMinutes(configuration),
            from = start, through = end, totalOrders = rows.Length,
            refundsEnabled = client.RefundsEnabled, refunds, canReviewRefunds = DocumentEndpoints.MayUseShopeeRefund(Grant(http)) &&
                Grant(http).Grants.Contains(DocumentRules.Permission("CreditMemo", true)), shops = shops.Select(shop =>
            {
                var shopOrders = rows.Where(row => row.source.Connection.ExternalResourceId == shop.Id).ToArray();
                var paid = shopOrders.Where(row => row.order!.Shopee!.PaidAt > 0 && !row.order.Cancelled).ToArray();
                return new { shop.Id, shop.Name, lastSyncedAt = lastSync.GetValueOrDefault(shop.Id), orders = shopOrders.Length,
                    paidOrders = paid.Length, paidOrderValue = paid.Sum(row => row.order!.Total ?? 0m) };
            }),
            items = rows.Take(250).Select(row => new { id = row.source.Id, shopId = row.source.Connection.ExternalResourceId,
                orderId = row.order!.Id, row.source.Date, row.order.Status, row.order.Total,
                invoiceReference = ShopeeCreditMemos.InvoiceReference(row.source.Connection.ExternalResourceId, row.order.Id) }) });
    }

    private static async Task<IResult> ShopeeSync(Guid subscriber, Guid company, string shopId, DateOnly? from, DateOnly? through,
        HttpContext http, EfiscalDbContext db, ShopeeSandboxClient client, ShopeeSalesSync sync, CancellationToken ct)
    {
        if (!MockAccess(http) || ShopeeShops(client, subscriber, company).SingleOrDefault(shop => shop.Id == shopId) is not { } shop)
            return TenantAccess.Missing();
        var (start, end) = SandboxSalesDates(from, through, 15);
        try
        {
            var result = await sync.Run(subscriber, company, shop, start, end, http.UserId(), async token =>
                await CompanyAccess(db, http, subscriber, company, Manage, token) is not null && MockAccess(http) &&
                ShopeeShops(client, subscriber, company).Contains(shop), ct);
            return result is null ? TenantAccess.Missing() : Results.Ok(result);
        }
        catch (ShopeeReadException error) { return ApiSupport.Problem(502, error.Message); }
    }
}
