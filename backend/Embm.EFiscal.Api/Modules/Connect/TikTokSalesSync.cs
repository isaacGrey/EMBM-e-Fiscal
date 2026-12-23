using System.Text.Json;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed class TikTokSalesSync(TikTokSandboxClient client, MarketplaceSalesStore store)
{
    public async Task<MarketplaceSalesSyncResult?> Run(Guid subscriber, Guid company, TikTokShopBinding shop,
        DateOnly start, DateOnly end, Guid? actor, Func<CancellationToken, Task<bool>> authorized, CancellationToken ct)
    {
        var version = await store.ApprovedVersion(subscriber, company, "tiktok", ct);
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

        return await store.Save(subscriber, company, version, "TikTokSandbox", "TikTok", shop.Id, shop.Name, remote,
            RefreshTikTokOrder, actor, authorized, ct);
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
