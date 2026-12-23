using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed record ShopeeOrderFacts(long UpdatedAt, long PaidAt);
internal sealed record ShopeeShop(string Id, string Name, string Token);
internal sealed class ShopeeReadException(string message) : Exception(message);

internal sealed class ShopeeSandboxClient(HttpClient http, IConfiguration config)
{
    internal const string Section = "ShopeeSandbox";
    internal const string Account = "ShopeeSandbox";
    private const string Origin = "https://partner.test-stable.shopeemobile.com";
    private const string OrderList = "/api/v2/order/get_order_list";
    private const string OrderDetail = "/api/v2/order/get_order_detail";
    private static readonly TimeSpan ManilaOffset = TimeSpan.FromHours(8);

    public (Guid Subscriber, Guid Company, ShopeeShop Shop)[] Bindings()
    {
        if (!config.GetValue<bool>(Section + ":Enabled")) return [];
        var rows = config.GetSection(Section + ":Shops").GetChildren().ToArray();
        return rows.Where(row => Guid.TryParse(row["SubscriberId"], out _) && Guid.TryParse(row["CompanyId"], out _) &&
                ValidShopId(row["ShopId"]) && !string.IsNullOrWhiteSpace(row["Name"]) && row["Name"]!.Length <= 120 &&
                !string.IsNullOrWhiteSpace(row["AccessToken"]) && rows.Count(other => other["ShopId"] == row["ShopId"]) == 1)
            .Select(row => (Guid.Parse(row["SubscriberId"]!), Guid.Parse(row["CompanyId"]!),
                new ShopeeShop(row["ShopId"]!, row["Name"]!, row["AccessToken"]!))).ToArray();
    }

    private static bool ValidShopId(string? value) => value is { Length: > 0 and <= 20 } && value[0] != '0' &&
        value.All(char.IsAsciiDigit) && ulong.TryParse(value, out _);

    public async Task<ProviderOrder[]> Read(ShopeeShop shop, DateOnly from, DateOnly through, CancellationToken ct)
    {
        var info = await Get(shop, "/api/v2/shop/get_shop_info", [], ct);
        if (Text(info, "region") != "PH")
            throw new ShopeeReadException("Shopee did not confirm a Philippine shop.");

        var fromTime = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), ManilaOffset).ToUnixTimeSeconds();
        var endTime = new DateTimeOffset(through.AddDays(1).ToDateTime(TimeOnly.MinValue), ManilaOffset).ToUnixTimeSeconds() - 1;
        var throughTime = Math.Min(endTime, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var timeField in new[] { "create_time", "update_time" })
        {
            var cursors = new HashSet<string>(StringComparer.Ordinal);
            Dictionary<string, string?> filters = new()
            {
                ["time_range_field"] = timeField, ["time_from"] = fromTime.ToString(CultureInfo.InvariantCulture),
                ["time_to"] = throughTime.ToString(CultureInfo.InvariantCulture), ["page_size"] = "50"
            };
            for (var page = 0; ; page++)
            {
                var response = (await Get(shop, OrderList, filters, ct)).GetProperty("response");
                foreach (var row in response.GetProperty("order_list").EnumerateArray()) ids.Add(OrderId(row));
                if (!response.GetProperty("more").GetBoolean()) break;
                var cursor = Text(response, "next_cursor");
                if (page >= 9 || cursor is not { Length: > 0 and <= 256 } || !cursors.Add(cursor))
                    throw new ShopeeReadException("Shopee returned too many pages or repeated a cursor. Sync a shorter date range.");
                filters["cursor"] = cursor;
            }
        }

        var orders = new List<ProviderOrder>();
        foreach (var batch in ids.Chunk(50))
        {
            var response = (await Get(shop, OrderDetail, new()
            {
                ["order_sn_list"] = string.Join(",", batch), ["response_optional_fields"] = "total_amount,pay_time"
            }, ct)).GetProperty("response");
            var expected = batch.ToHashSet(StringComparer.Ordinal);
            foreach (var row in response.GetProperty("order_list").EnumerateArray())
            {
                var id = OrderId(row);
                if (!expected.Remove(id) || Text(row, "region") != "PH" || Text(row, "currency") != "PHP")
                    throw new ShopeeReadException("Shopee returned an order outside the expected Philippine order set.");
                var status = Text(row, "order_status");
                if (status is not { Length: > 0 and <= 40 } || !status.All(c => char.IsAsciiLetterUpper(c) || c == '_'))
                    throw new ShopeeReadException("Shopee returned an invalid order status.");
                var created = row.GetProperty("create_time").GetInt64();
                var updated = row.GetProperty("update_time").GetInt64();
                var paid = row.TryGetProperty("pay_time", out var payment) && payment.ValueKind == JsonValueKind.Number ? payment.GetInt64() : 0;
                decimal? total = row.TryGetProperty("total_amount", out var amount) && amount.ValueKind == JsonValueKind.Number &&
                    amount.TryGetDecimal(out var value) && value >= 0 ? value : null;
                if (updated < created || created <= 0 || paid < 0 || paid > 0 && total is null)
                    throw new ShopeeReadException("Shopee returned incomplete or invalid order amounts or timestamps.");
                var date = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(created).ToOffset(ManilaOffset).DateTime);
                orders.Add(new(id, id, date, "PHP", status, "", "", [], Cancelled: status == "CANCELLED",
                    Total: total, Shopee: new(updated, paid)));
            }
            if (expected.Count > 0) throw new ShopeeReadException("Shopee did not return all requested order details.");
        }
        return orders.ToArray();
    }

    private async Task<JsonElement> Get(ShopeeShop shop, string path, Dictionary<string, string?> fields, CancellationToken ct)
    {
        var partner = config[Section + ":PartnerId"];
        var key = config[Section + ":PartnerKey"];
        if (!ValidShopId(partner) || string.IsNullOrWhiteSpace(key)) throw new ShopeeReadException("The Shopee sandbox app is not configured.");
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var input = partner + path + timestamp + shop.Token + shop.Id;
        var query = new Dictionary<string, string?>(fields)
        {
            ["partner_id"] = partner, ["timestamp"] = timestamp, ["access_token"] = shop.Token, ["shop_id"] = shop.Id,
            ["sign"] = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(input)))
        };
        using var response = await http.GetAsync(QueryHelpers.AddQueryString(Origin + path, query), ct);
        if (!response.IsSuccessStatusCode) throw new ShopeeReadException("Shopee rejected the sandbox request or is temporarily unavailable.");
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        if (payload.ValueKind != JsonValueKind.Object || payload.TryGetProperty("error", out var error) &&
            (error.ValueKind != JsonValueKind.String || error.GetString() != ""))
            throw new ShopeeReadException("Shopee did not return usable data. Check the shop authorization and app permissions.");
        return payload;
    }

    private static string OrderId(JsonElement row) => Text(row, "order_sn") is { Length: > 0 and <= 40 } id && id.All(char.IsAsciiLetterOrDigit)
        ? id : throw new ShopeeReadException("Shopee returned an invalid order number.");
    private static string? Text(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
