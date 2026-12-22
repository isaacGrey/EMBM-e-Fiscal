using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.Connect.ConnectorRules;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed record TikTokSyncResult(int Imported, int Updated, int AlreadyPresent);

internal sealed class TikTokSalesSync(EfiscalDbContext db, TikTokSandboxClient client, ConnectionRuntime runtime)
{
    public async Task<TikTokSyncResult?> Run(Guid subscriber, Guid company, TikTokShopBinding shop,
        DateOnly start, DateOnly end, Guid? actor, Func<CancellationToken, Task<bool>> authorized, CancellationToken ct)
    {
        var version = await runtime.Catalog().AsNoTracking().SingleOrDefaultAsync(v => v.Connector.Code == "tiktok" &&
            !v.Connector.Disabled && v.Connector.Lifecycle == null, ct);
        if (version is null) return null;

        ProviderOrder[] remote;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            remote = await client.Read(shop, start, end, timeout.Token);
        }
        catch (Exception error) when (!ct.IsCancellationRequested &&
            error is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException)
        { throw new TikTokReadException("TikTok could not provide valid sandbox sales data. No orders were saved."); }

        await using var tx = await db.LockSubscriberAsync(subscriber, ct);
        if (!(await authorized(ct)) ||
            await db.Set<Connector>().AnyAsync(row => row.Id == version.ConnectorId && (row.Disabled || row.Lifecycle != null), ct))
            return null;
        var link = await runtime.Scoped(subscriber, company).SingleOrDefaultAsync(row => row.ConnectorId == version.ConnectorId &&
            row.ExternalAccountId == "TikTokSandbox" && row.ExternalResourceId == shop.Id, ct);
        if (link is null)
        {
            link = new ExternalConnection { SubscriberId = subscriber, CompanyId = company, ConnectorId = version.ConnectorId,
                ConnectorVersionId = version.Id, CreatedBy = actor.GetValueOrDefault(), ExternalAccountId = "TikTokSandbox",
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
        if (actor is not null || imported > 0 || updated > 0)
            db.Audit(actor is null ? "Connections.TikTokSalesAutomaticallySynchronized" : "Connections.TikTokSalesSynchronized",
                actor, subscriber, link.Id, company);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(imported, updated, remote.Length - imported - updated);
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

    internal static bool CompleteRefund(string status) => status == "RETURN_OR_REFUND_REQUEST_COMPLETE";
}
