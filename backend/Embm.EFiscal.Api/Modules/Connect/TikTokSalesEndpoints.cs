using System.Text.Json;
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
        HttpContext http, EfiscalDbContext db, TikTokSandboxClient client, CancellationToken ct)
    {
        if (!MockAccess(http)) return TenantAccess.Missing();
        var shops = client.Shops(subscriber, company);
        if (shops.Length == 0) return Results.Ok(new { enabled = false });
        var (start, end) = TikTokDates(from, through);
        var orders = await Sources(db, subscriber, company).Where(row => row.Connection.Version.Connector.Code == "tiktok" &&
            row.Date >= start && row.Date <= end).OrderByDescending(row => row.Date).ThenBy(row => row.Id).Take(5001).ToArrayAsync(ct);
        if (orders.Length > 5000) return ApiSupport.Invalid("dates", "Choose a shorter date range for this sales report.");
        var observations = await SourceObservations.Latest(db, subscriber, company, orders.Select(row => row.Id).ToArray(), ct);
        var rows = orders.Select(row => new { source = row, order = SourceObservations.Current(row, observations.GetValueOrDefault(row.Id)) })
            .Where(row => row.order?.TikTok is not null).ToArray();
        return Results.Ok(new { enabled = true, from = start, through = end, totalOrders = rows.Length,
            shops = shops.Select(shop =>
            {
                var ordersForShop = rows.Where(row => row.source.Connection.ExternalResourceId == shop.Id).ToArray();
                var paid = ordersForShop.Where(row => row.order!.TikTok!.PaidAt > 0 && !row.order.Cancelled).ToArray();
                var refundCount = ordersForShop.Sum(row => row.order!.TikTok!.Refunds.Count(refund => CompleteRefund(refund.Status)));
                return new { shop.Id, shop.Name, orders = ordersForShop.Length, paidOrders = paid.Length,
                    paidOrderValue = paid.Sum(row => row.order!.Total ?? 0m), completedRefunds = refundCount };
            }),
            items = rows.Take(250).Select(row => new { id = row.source.Id, shopId = row.source.Connection.ExternalResourceId,
                shop = row.source.Connection.ExternalResourceName, orderId = row.order!.Id, row.source.Date, row.order.Status, row.order.Total,
                refunds = row.order.TikTok!.Refunds.Select(refund => new { refund.Id, refund.Status }) }) });
    }

    private static async Task<IResult> TikTokSync(Guid subscriber, Guid company, string shopId, DateOnly? from, DateOnly? through,
        HttpContext http, EfiscalDbContext db, TikTokSandboxClient client, ConnectionRuntime runtime, CancellationToken ct)
    {
        if (!MockAccess(http) || client.Shops(subscriber, company).SingleOrDefault(shop => shop.Id == shopId) is not { } shop)
            return TenantAccess.Missing();
        var (start, end) = TikTokDates(from, through);
        var version = await runtime.Catalog().AsNoTracking().SingleOrDefaultAsync(v => v.Connector.Code == "tiktok" &&
            !v.Connector.Disabled && v.Connector.Lifecycle == null, ct);
        if (version is null) return TenantAccess.Missing();

        ProviderOrder[] remote;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            remote = await client.Read(shop, start, end, timeout.Token);
        }
        catch (TikTokReadException error) { return ApiSupport.Problem(502, error.Message); }
        catch (Exception error) when (!ct.IsCancellationRequested &&
            error is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException)
        { return ApiSupport.Problem(502, "TikTok could not provide valid sandbox sales data. No orders were saved."); }

        await using var tx = await db.LockSubscriberAsync(subscriber, ct);
        if (await CompanyAccess(db, http, subscriber, company, Manage, ct) is null || !MockAccess(http) ||
            await db.Set<Connector>().AnyAsync(row => row.Id == version.ConnectorId && (row.Disabled || row.Lifecycle != null), ct))
            return TenantAccess.Missing();
        var link = await runtime.Scoped(subscriber, company).SingleOrDefaultAsync(row => row.ConnectorId == version.ConnectorId &&
            row.ExternalAccountId == "TikTokSandbox" && row.ExternalResourceId == shop.Id, ct);
        if (link is null)
        {
            link = new ExternalConnection { SubscriberId = subscriber, CompanyId = company, ConnectorId = version.ConnectorId,
                ConnectorVersionId = version.Id, CreatedBy = http.UserId(), ExternalAccountId = "TikTokSandbox",
                ExternalResourceId = shop.Id, ExternalResourceName = shop.Name, Name = shop.Name,
                ResourceType = "Store", Status = "Connected", MappingStatus = "Not Required" };
            db.ConnectionCredentials.Add(new ConnectionCredential { Id = link.CredentialReference, SubscriberId = subscriber, CompanyId = company });
            db.ExternalConnections.Add(link);
        }
        link.LastSuccessfulTest = DateTimeOffset.UtcNow;

        var keys = remote.Select(order => order.Id).ToArray();
        var existing = await db.SourceOrders.AsNoTracking().Where(row => row.SubscriberId == subscriber && row.CompanyId == company &&
            row.ConnectionId == link.Id && keys.Contains(row.ExternalOrderId)).ToDictionaryAsync(row => row.ExternalOrderId, ct);
        var latest = await SourceObservations.Latest(db, subscriber, company, existing.Values.Select(row => row.Id).ToArray(), ct);
        var imported = 0;
        var updated = 0;
        foreach (var order in remote)
        {
            if (!existing.TryGetValue(order.Id, out var source))
            {
                db.SourceOrders.Add(new SourceOrder { SubscriberId = subscriber, CompanyId = company, ConnectionId = link.Id,
                    ExternalOrderId = order.Id, Reference = order.Id, Date = order.OrderedOn, Status = order.Status,
                    Currency = order.Currency, Data = Freeze(order) });
                imported++;
                continue;
            }
            var prior = SourceObservations.Current(source, latest.GetValueOrDefault(source.Id))!;
            var revision = RefreshTikTokOrder(prior, order);
            if (revision is null) continue;
            db.SourceOrderObservations.Add(new SourceOrderObservation { SubscriberId = subscriber, CompanyId = company,
                SourceOrderId = source.Id, Revision = revision.Revision, Snapshot = Freeze(revision) });
            updated++;
        }
        Audit(db, http, link, "TikTokSalesSynchronized");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { imported, updated, alreadyPresent = remote.Length - imported - updated });
    }

    private static ProviderOrder? RefreshTikTokOrder(ProviderOrder prior, ProviderOrder next)
    {
        var current = prior.TikTok!;
        var incoming = next.TikTok!;
        var merged = current.Refunds.Concat(incoming.Refunds).GroupBy(refund => refund.Id)
            .Select(group => group.OrderByDescending(refund => refund.UpdatedAt).ThenByDescending(refund => CompleteRefund(refund.Status)).First())
            .OrderBy(refund => refund.Id, StringComparer.Ordinal).ToArray();
        var updated = incoming.UpdatedAt >= current.UpdatedAt ? next : prior;
        if (updated.Status == prior.Status && updated.Total == prior.Total &&
            updated.TikTok!.PaidAt == current.PaidAt && updated.TikTok.UpdatedAt == current.UpdatedAt && merged.SequenceEqual(current.Refunds)) return null;
        return updated with { Revision = prior.Revision + 1, TikTok = updated.TikTok! with { Refunds = merged } };
    }

    private static bool CompleteRefund(string status) => status == "RETURN_OR_REFUND_REQUEST_COMPLETE";
    private static (DateOnly, DateOnly) TikTokDates(DateOnly? from, DateOnly? through)
    {
        var today = TenantEndpoints.ManilaDate();
        var end = through ?? today;
        Require(end.Year >= 2020 && end <= today, "Choose a valid end date through today.");
        var start = from ?? end.AddDays(-6);
        Require(start.Year >= 2020 && end >= start && end <= today && end.DayNumber - start.DayNumber < 31,
            "Choose an inclusive date range of up to 31 days ending today or earlier.");
        return (start, end);
    }
}
