using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed record TikTokRefund(string Id, string Status, long UpdatedAt);
internal sealed record TikTokOrderFacts(long UpdatedAt, long PaidAt, TikTokRefund[] Refunds);
internal sealed record TikTokShopBinding(string Id, string Name, string Token);

internal sealed class TikTokSandboxClient(HttpClient http, IConfiguration config)
{
    private const string Origin = "https://open-api.tiktokglobalshop.com";
    private const string OrderList = "/order/202309/orders/search";
    private const string OrderDetails = "/order/202309/orders";
    private const string Returns = "/return_refund/202610/returns/search";
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    public TikTokShopBinding[] Shops(Guid subscriber, Guid company) =>
        Bindings().Where(binding => binding.Subscriber == subscriber && binding.Company == company)
            .Select(binding => binding.Shop).ToArray();

    public (Guid Subscriber, Guid Company, TikTokShopBinding Shop)[] Bindings()
    {
        if (!config.GetValue<bool>("TikTokSandbox:Enabled")) return [];
        var rows = config.GetSection("TikTokSandbox:Shops").GetChildren().ToArray();
        return rows.Where(row => Guid.TryParse(row["SubscriberId"], out _) &&
                Guid.TryParse(row["CompanyId"], out _) && IsIdentifier(row["ShopId"]) &&
                !string.IsNullOrWhiteSpace(row["Name"]) && !string.IsNullOrWhiteSpace(row["AccessToken"]))
            .Where(row => rows.Count(other => other["ShopId"] == row["ShopId"]) == 1)
            .Select(row => (Guid.Parse(row["SubscriberId"]!), Guid.Parse(row["CompanyId"]!),
                new TikTokShopBinding(row["ShopId"]!, row["Name"]!, row["AccessToken"]!))).ToArray();
    }

    private static bool IsIdentifier(string? value) => value is { Length: > 0 and <= 40 } && value.All(char.IsAsciiDigit);

    public async Task<ProviderOrder[]> Read(TikTokShopBinding shop, DateOnly from, DateOnly through, CancellationToken ct)
    {
        var authorization = await Call(HttpMethod.Get, "/authorization/202309/shops", shop.Token, [], null, ct);
        var authorized = authorization.GetProperty("shops").EnumerateArray().SingleOrDefault(row =>
            row.GetProperty("id").GetString() == shop.Id && row.GetProperty("region").GetString() == "PH");
        if (authorized.ValueKind != JsonValueKind.Object || Text(authorized, "cipher") is not { Length: > 0 } cipher)
            throw new TikTokReadException("TikTok did not authorize this Philippine shop.");

        long UnixDay(DateOnly day) => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        var since = UnixDay(from);
        var until = UnixDay(through.AddDays(1));
        var orderRows = new Dictionary<string, ProviderOrder>();
        var created = await Pages(OrderList, "orders", shop.Token, cipher, new { create_time_ge = since, create_time_lt = until }, ct);
        var changed = await Pages(OrderList, "orders", shop.Token, cipher, new { update_time_ge = since, update_time_lt = until }, ct);
        foreach (var row in created.Concat(changed))
        {
            var order = NormalizeOrder(row);
            if (!orderRows.TryGetValue(order.Id, out var previous) || order.TikTok!.UpdatedAt >= previous.TikTok!.UpdatedAt)
                orderRows[order.Id] = order;
        }
        var returns = await Pages(Returns, "return_orders", shop.Token, cipher,
            new { update_time_ge = since, update_time_lt = until, return_types = new[] { "REFUND", "RETURN_AND_REFUND" } }, ct);
        var refunds = returns.Where(row => Text(row, "return_type") is "REFUND" or "RETURN_AND_REFUND")
            .GroupBy(row => Identifier(row, "order_id"));
        foreach (var group in refunds)
        {
            var orderId = group.Key;
            if (!orderRows.TryGetValue(orderId, out var original))
            {
                var detail = await Call(HttpMethod.Get, OrderDetails, shop.Token, new() { ["shop_cipher"] = cipher, ["ids"] = orderId }, null, ct);
                var match = detail.GetProperty("orders").EnumerateArray().SingleOrDefault(row => Identifier(row, "id") == orderId);
                if (match.ValueKind != JsonValueKind.Object)
                    throw new TikTokReadException("A TikTok refund does not have an accessible original order.");
                original = NormalizeOrder(match);
            }
            var linked = group.Select(row => new TikTokRefund(Identifier(row, "return_id"), Text(row, "return_status") ?? "Unknown", Number(row, "update_time")))
                .GroupBy(row => row.Id).Select(rows => rows.MaxBy(row => row.UpdatedAt)!).OrderBy(row => row.Id, StringComparer.Ordinal).ToArray();
            orderRows[orderId] = original with { TikTok = original.TikTok! with { Refunds = linked } };
        }
        return orderRows.Values.ToArray();
    }

    private async Task<List<JsonElement>> Pages(string path, string field, string token, string cipher, object filter, CancellationToken ct)
    {
        List<JsonElement> rows = [];
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        var query = new Dictionary<string, string?> { ["shop_cipher"] = cipher, ["page_size"] = "25" };
        for (var page = 0; page < 10; page++)
        {
            var data = await Call(HttpMethod.Post, path, token, query, filter, ct);
            if (data.TryGetProperty(field, out var items)) rows.AddRange(items.EnumerateArray());
            var next = Text(data, "next_page_token");
            if (string.IsNullOrEmpty(next)) return rows;
            if (!cursors.Add(next)) break;
            query["page_token"] = next;
        }
        throw new TikTokReadException("The shop returned too many pages or repeated a cursor. Sync a shorter date range.");
    }

    private async Task<JsonElement> Call(HttpMethod method, string path, string token, Dictionary<string, string?> parameters, object? body, CancellationToken ct)
    {
        var key = config["TikTokSandbox:AppKey"];
        var secret = config["TikTokSandbox:AppSecret"];
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(secret))
            throw new TikTokReadException("The TikTok sandbox app is not configured.");
        var query = new Dictionary<string, string?>(parameters) { ["app_key"] = key,
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) };
        var json = body is null ? "" : JsonSerializer.Serialize(body);
        var signatureInput = secret + path + string.Concat(query.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Key + pair.Value)) + json + secret;
        query["sign"] = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(signatureInput))).ToLowerInvariant();
        using var request = new HttpRequestMessage(method, QueryHelpers.AddQueryString(Origin + path, query));
        request.Headers.Add("x-tts-access-token", token);
        if (body is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw new TikTokReadException("TikTok rejected the request or is temporarily unavailable.");
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        if (!payload.TryGetProperty("code", out var code) || code.GetInt32() != 0 ||
            !payload.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            throw new TikTokReadException("TikTok did not return usable sales data. Verify the sandbox authorization and app scopes.");
        return data;
    }

    private static ProviderOrder NormalizeOrder(JsonElement row)
    {
        var id = Identifier(row, "id");
        var status = Text(row, "status") ?? "Unknown";
        var paid = Number(row, "paid_time");
        decimal? total = null;
        if (row.TryGetProperty("payment", out var payment) && payment.ValueKind == JsonValueKind.Object &&
            Text(payment, "currency") == "PHP" && decimal.TryParse(Text(payment, "total_amount"),
                NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
            total = amount;
        else if (paid > 0 || status is not ("UNPAID" or "CANCELLED"))
            throw new TikTokReadException("An order does not contain a valid PHP total.");
        var ordered = DateTimeOffset.FromUnixTimeSeconds(row.GetProperty("create_time").GetInt64());
        return new ProviderOrder(id, id, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ordered, Manila).DateTime), "PHP", status,
            "", "", [], Cancelled: status == "CANCELLED", Total: total,
            TikTok: new(Number(row, "update_time"), paid, []));
    }

    private static string Identifier(JsonElement value, string property) => Text(value, property) is { } id && IsIdentifier(id)
        ? id : throw new TikTokReadException("TikTok returned an invalid order or refund identifier.");
    private static string? Text(JsonElement value, string property) =>
        value.TryGetProperty(property, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() : null;
    private static long Number(JsonElement value, string property) =>
        value.TryGetProperty(property, out var item) && item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var number) ? number : 0;
}

internal sealed class TikTokReadException(string message) : Exception(message);
