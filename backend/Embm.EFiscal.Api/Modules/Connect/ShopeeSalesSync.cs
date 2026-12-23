using System.Text.Json;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed class ShopeeSalesSync(ShopeeSandboxClient client, MarketplaceSalesStore store)
{
    public async Task<MarketplaceSalesSyncResult?> Run(Guid subscriber, Guid company, ShopeeShop shop,
        DateOnly from, DateOnly through, Guid? actor, Func<CancellationToken, Task<bool>> authorized, CancellationToken ct)
    {
        var version = await store.ApprovedVersion(subscriber, company, "shopee", ct);
        if (version is null) return null;
        ProviderOrder[] orders;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            orders = await client.Read(shop, from, through, timeout.Token);
        }
        catch (Exception error) when (!ct.IsCancellationRequested && error is
            HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException or FormatException)
        { throw new ShopeeReadException("Shopee could not provide valid sandbox sales data. No orders were saved."); }
        return await store.Save(subscriber, company, version, ShopeeSandboxClient.Account, "Shopee", shop.Id, shop.Name, orders,
            Refresh, actor, authorized, ct);
    }

    private static ProviderOrder? Refresh(ProviderOrder prior, ProviderOrder incoming)
    {
        if (prior.Shopee is not { } current) return incoming with { Revision = prior.Revision + 1 };
        var updated = current.UpdatedAt > incoming.Shopee!.UpdatedAt ? prior : incoming;
        var originalRefunds = current.Refunds ?? [];
        var refunds = originalRefunds.Concat(incoming.Shopee.Refunds ?? []).GroupBy(refund => refund.Id)
            .Select(group => group.OrderByDescending(refund => refund.UpdatedAt).First())
            .OrderBy(refund => refund.Id, StringComparer.Ordinal).ToArray();
        var facts = updated.Shopee!;
        if (current.UpdatedAt == facts.UpdatedAt && current.PaidAt == facts.PaidAt && prior.Status == updated.Status &&
            prior.Total == updated.Total && originalRefunds.Length == refunds.Length && originalRefunds.Zip(refunds).All(pair =>
                pair.First with { Items = null } == pair.Second with { Items = null } &&
                (pair.First.Items ?? []).SequenceEqual(pair.Second.Items ?? []))) return null;
        return updated with { Revision = prior.Revision + 1, Shopee = facts with { Refunds = refunds.Length == 0 ? null : refunds } };
    }
}
