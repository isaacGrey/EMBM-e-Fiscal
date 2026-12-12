using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Embm.EFiscal.Api.Modules.Billing;

internal record SandboxSession(string Id, string? CheckoutUrl, string Status, string? PaymentId, string Digest);
internal sealed class SandboxUnavailable : Exception { }

internal sealed class PayMongoSandbox(HttpClient client, IConfiguration configuration)
{
    public const string Provider = "PayMongoSandbox";
    private string Key => configuration["Billing:PayMongo:TestSecretKey"] ?? "";
    private string Origin => configuration["Identity:PublicOrigin"] ?? "http://127.0.0.1:5173";
    public bool Available => Key.StartsWith("sk_test_", StringComparison.Ordinal) && Key.Length > 8
        && Uri.TryCreate(Origin, UriKind.Absolute, out var origin) && origin.IsLoopback && origin.Scheme is "http" or "https";

    public Task<SandboxSession> Create(Guid order, CancellationToken ct)
    {
        var returnUrl = new Uri(new Uri(Origin), $"/portal/client/checkout/{order:D}?returned=1").AbsoluteUri;
        var attributes = new
        {
            reference_number = order.ToString("N"),
            description = "eFiscal one-year subscription payment test",
            line_items = new[] { new { name = "eFiscal subscription payment test", amount = 100, currency = "PHP", quantity = 1 } },
            payment_method_types = new[] { "gcash", "card" },
            success_url = returnUrl,
            cancel_url = returnUrl,
            send_email_receipt = false
        };
        return Send(HttpMethod.Post, "", order, new { data = new { attributes } }, ct);
    }

    public Task<SandboxSession> Read(string id, Guid order, CancellationToken ct) =>
        ProviderId(id, "cs_") ? Send(HttpMethod.Get, "/" + id, order, null, ct) : throw new SandboxUnavailable();

    private async Task<SandboxSession> Send(HttpMethod method, string path, Guid order, object? data, CancellationToken ct)
    {
        if (!Available) throw new SandboxUnavailable();
        using var request = new HttpRequestMessage(method, "https://api.paymongo.com/v1/checkout_sessions" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(Key + ":")));
        if (data is not null) request.Content = JsonContent.Create(data);
        try
        {
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) throw new SandboxUnavailable();
            using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: ct);
            if (json is null) throw new SandboxUnavailable();
            return Parse(json.RootElement.GetProperty("data"), path, order);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException ||
                                      error is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new SandboxUnavailable();
        }
    }

    private static SandboxSession Parse(JsonElement session, string path, Guid order)
    {
        var id = session.GetProperty("id").GetString();
        var attributes = session.GetProperty("attributes");
        if (!ProviderId(id, "cs_") || (path.Length > 0 && path != "/" + id) ||
            attributes.GetProperty("livemode").ValueKind != JsonValueKind.False ||
            attributes.GetProperty("reference_number").GetString() != order.ToString("N"))
            throw new SandboxUnavailable();
        var payments = attributes.GetProperty("payments").EnumerateArray()
            .Where(p => p.GetProperty("attributes").GetProperty("status").GetString() == "paid").ToArray();
        if (payments.Length > 1) throw new SandboxUnavailable();
        string? paymentId = null;
        if (payments.Length == 1)
        {
            var payment = payments[0].GetProperty("attributes");
            paymentId = payments[0].GetProperty("id").GetString();
            if (!ProviderId(paymentId, "pay_") || payment.GetProperty("amount").GetInt32() != 100 ||
                payment.GetProperty("currency").GetString() != "PHP" ||
                payment.GetProperty("source").GetProperty("type").GetString() is not ("card" or "gcash"))
                throw new SandboxUnavailable();
        }
        var rawUrl = attributes.GetProperty("checkout_url").GetString();
        var checkoutUrl = Uri.TryCreate(rawUrl, UriKind.Absolute, out var url) && url.Scheme == "https" && url.IsDefaultPort &&
            url.Host == "checkout.paymongo.com" && url.UserInfo.Length == 0 ? url.AbsoluteUri : null;
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes($"{id}/{order:N}/{paymentId}/PHP/100")));
        return new(id!, checkoutUrl, attributes.GetProperty("status").GetString() ?? "", paymentId, digest);
    }

    private static bool ProviderId(string? value, string prefix) => value is { Length: > 4 and <= 100 } &&
        value.StartsWith(prefix, StringComparison.Ordinal) && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}
