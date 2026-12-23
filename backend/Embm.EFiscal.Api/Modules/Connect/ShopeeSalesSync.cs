using System.Text.Json;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed class ShopeeSalesSync(ShopeeSandboxClient client, MarketplaceSalesStore store)
{
    public async Task<MarketplaceSalesSyncResult?> Run(Guid subscriber, Guid company, ShopeeShop shop,
        DateOnly from, DateOnly through, Guid? actor, Func<CancellationToken, Task<bool>> authorized, CancellationToken ct)
    {
        var version = await store.ActiveVersion("shopee", ct);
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

    private static ProviderOrder? Refresh(ProviderOrder prior, ProviderOrder incoming) =>
        prior.Shopee is not null && (prior.Shopee.UpdatedAt > incoming.Shopee!.UpdatedAt ||
            prior.Shopee == incoming.Shopee && prior.Status == incoming.Status && prior.Total == incoming.Total)
            ? null : incoming with { Revision = prior.Revision + 1 };
}
