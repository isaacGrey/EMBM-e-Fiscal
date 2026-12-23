using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Documents;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed record ShopeeRefundInput(Guid SourceOrderId, string ReturnId);
internal sealed record ShopeeCreditEvidence(string ShopId, string OrderId, string ReturnId, decimal Amount, long UpdatedAt);
internal sealed record ShopeeCreditReview(ShopeeCreditEvidence Evidence, string Status, bool Ready,
    Guid? InvoiceId, string? InvoiceNumber, Guid? CreditMemoId, string? Message, ShopeeRefundItem[]? Items = null);

internal sealed class ShopeeCreditMemos(EfiscalDbContext db, IConfiguration config)
{
    internal static string InvoiceReference(string shop, string order) => $"Shopee-{shop}-{order}";

    public async Task<ShopeeCreditReview?> Review(Guid subscriber, Guid company, ShopeeRefundInput input, CancellationToken ct)
    {
        if (input.ReturnId is not { Length: > 0 and <= 40 } || !input.ReturnId.All(char.IsAsciiLetterOrDigit)) return null;
        if (!await IntegrationRequests.Allowed(db, subscriber, company, "shopee", ct)) return null;
        var order = await db.SourceOrders.AsNoTracking().Include(row => row.Connection).ThenInclude(link => link.Version)
            .ThenInclude(version => version.Connector).SingleOrDefaultAsync(row => row.SubscriberId == subscriber &&
                row.CompanyId == company && row.Id == input.SourceOrderId && row.Connection.ExternalAccountId == ShopeeSandboxClient.Account &&
                row.Connection.Status == "Connected" && row.Connection.Version.Connector.Code == "shopee" &&
                !row.Connection.Version.Connector.Disabled && row.Connection.Version.Connector.Lifecycle == null, ct);
        if (order is null) return null;
        var shop = order.Connection.ExternalResourceId;
        if (!ShopeeSandboxClient.Bindings(config).Any(row => row.Subscriber == subscriber && row.Company == company && row.Shop.Id == shop)) return null;
        var update = await SourceObservations.Latest(db, subscriber, company, [order.Id], ct);
        var refund = SourceObservations.Current(order, update.GetValueOrDefault(order.Id))?.Shopee?.Refunds?
            .SingleOrDefault(row => row.Id == input.ReturnId);
        if (refund is null) return null;
        var evidence = new ShopeeCreditEvidence(shop, order.ExternalOrderId, refund.Id, refund.Amount, refund.UpdatedAt);
        var docs = db.FiscalDocuments.AsNoTracking().Where(doc => doc.SubscriberId == subscriber && doc.CompanyId == company && doc.DevelopmentFixture);
        var posted = await docs.Where(doc => doc.Type == "CreditMemo" && EF.Functions.JsonContains(doc.Snapshot.Header,
                DocumentRules.Freeze(new { shopeeRefund = new { shopId = shop, returnId = refund.Id } })))
            .Select(doc => (Guid?)doc.Id).FirstOrDefaultAsync(ct);
        if (posted is not null) return new(evidence, refund.Status, false, null, null, posted, "A Credit Memo already exists for this refund.");

        var key = ConnectionRuntime.OrderKey(order.Id);
        var reference = InvoiceReference(shop, order.ExternalOrderId);
        var matches = await docs.Where(doc => doc.Type == "SalesInvoice" && doc.Currency == "PHP" &&
                (doc.ExternalOrderKey == key || doc.ExternalOrderKey == null && doc.Snapshot.Header.GetProperty("externalReference").GetString() == reference))
            .Select(doc => new { doc.Id, doc.Number }).Take(2).ToArrayAsync(ct);
        if (matches is not [var invoice]) return new(evidence, refund.Status, false, null, null, null,
            matches.Length == 0 ? $"No posted invoice matches external reference {reference}." : "More than one posted invoice matches this order.");
        return new(evidence, refund.Status, refund.Paid, invoice.Id, invoice.Number, null,
            refund.Paid ? null : "Shopee has yet to confirm a paid refund.", refund.Items);
    }
}
