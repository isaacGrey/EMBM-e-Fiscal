using Embm.EFiscal.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.Connect.ConnectorRules;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed record MarketplaceSalesSyncResult(int Imported, int Updated, int AlreadyPresent);

internal sealed class MarketplaceSalesStore(EfiscalDbContext db, ConnectionRuntime runtime)
{
    public Task<ConnectorVersion?> ActiveVersion(string code, CancellationToken ct) =>
        runtime.Catalog().AsNoTracking().SingleOrDefaultAsync(v => v.Connector.Code == code &&
            !v.Connector.Disabled && v.Connector.Lifecycle == null, ct);

    public async Task<ConnectorVersion?> ApprovedVersion(Guid subscriber, Guid company, string code, CancellationToken ct) =>
        await IntegrationRequests.Allowed(db, subscriber, company, code, ct) ? await ActiveVersion(code, ct) : null;

    public async Task<MarketplaceSalesSyncResult?> Save(Guid subscriber, Guid company, ConnectorVersion version,
        string account, string provider, string shopId, string shopName, ProviderOrder[] remote,
        Func<ProviderOrder, ProviderOrder, ProviderOrder?> refresh, Guid? actor, Func<CancellationToken, Task<bool>> authorized, CancellationToken ct)
    {
        await using var tx = await db.LockSubscriberAsync(subscriber, ct);
        if (!(await authorized(ct)) || !await IntegrationRequests.Company(db, subscriber, company)
                .AnyAsync(x => x.ConnectorId == version.ConnectorId && x.Status == IntegrationRequests.Approved, ct) ||
            await db.Set<Connector>().AnyAsync(row => row.Id == version.ConnectorId && (row.Disabled || row.Lifecycle != null), ct))
            return null;
        var link = await runtime.Scoped(subscriber, company).SingleOrDefaultAsync(row => row.ConnectorId == version.ConnectorId &&
            row.ExternalAccountId == account && row.ExternalResourceId == shopId, ct);
        if (link?.Status == "Disconnected") return null;
        if (link is null)
        {
            link = new ExternalConnection { SubscriberId = subscriber, CompanyId = company, ConnectorId = version.ConnectorId,
                ConnectorVersionId = version.Id, CreatedBy = actor.GetValueOrDefault(), ExternalAccountId = account,
                ExternalResourceId = shopId, ExternalResourceName = shopName, Name = shopName,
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
            var revision = refresh(prior, order);
            if (revision is null) continue;
            db.SourceOrderObservations.Add(new SourceOrderObservation { SubscriberId = subscriber, CompanyId = company,
                SourceOrderId = source.Id, Revision = revision.Revision, Snapshot = Freeze(revision) });
            updated++;
        }
        if (actor is not null || imported > 0 || updated > 0)
            db.Audit(actor is null ? "Connections." + provider + "SalesAutomaticallySynchronized" : "Connections." + provider + "SalesSynchronized",
                actor, subscriber, link.Id, company);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(imported, updated, remote.Length - imported - updated);
    }

}
