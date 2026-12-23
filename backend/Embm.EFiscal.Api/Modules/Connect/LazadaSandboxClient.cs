using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed record LazadaToken(string Access, DateTimeOffset ExpiresAt, string? Refresh, DateTimeOffset? RefreshExpiresAt);
internal sealed class LazadaAuthorizationException(string message) : Exception(message);

internal sealed class LazadaSandboxClient(HttpClient http, IConfiguration config)
{
    internal const string Section = "LazadaSandbox";
    internal const string Account = "LazadaSandbox";
    private const string Origin = "https://auth.lazada.com";

    public string AppKey => config[Section + ":AppKey"] ?? "";

    private Uri? Callback => Uri.TryCreate(config[Section + ":CallbackUri"], UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && uri.Query.Length == 0
        ? uri : null;

    public string AuthorizeUrl(string state) => QueryHelpers.AddQueryString(Origin + "/oauth/authorize", new Dictionary<string, string?>
    { ["response_type"] = "code", ["force_auth"] = "true", ["client_id"] = AppKey, ["redirect_uri"] = Callback!.AbsoluteUri, ["state"] = state });

    public (string Code, string State)? ReadCallback(string? input)
    {
        if (input is not { Length: > 0 and <= 4096 } || Callback is not { } expected ||
            !Uri.TryCreate(input, UriKind.Absolute, out var actual) || actual.UserInfo.Length != 0 || actual.Fragment.Length != 0 ||
            actual.GetLeftPart(UriPartial.Path) != expected.GetLeftPart(UriPartial.Path)) return null;
        var query = QueryHelpers.ParseQuery(actual.Query);
        return query.TryGetValue("code", out var code) && code.Count == 1 && IsToken(code[0]) &&
            query.TryGetValue("state", out var state) && state.Count == 1 && IsToken(state[0]) ? (code[0]!, state[0]!) : null;
    }

    public string[] Sellers(Guid subscriber, Guid company)
    {
        if (!config.GetValue<bool>(Section + ":Enabled") || !IsToken(AppKey) || AppKey.Length > 120 ||
            string.IsNullOrWhiteSpace(config[Section + ":AppSecret"]) || Callback is null) return [];
        var rows = config.GetSection(Section + ":Shops").GetChildren().ToArray();
        return rows.Where(row => Guid.TryParse(row["SubscriberId"], out var sub) && sub == subscriber &&
                Guid.TryParse(row["CompanyId"], out var file) && file == company && IsSellerId(row["SellerId"]) &&
                rows.Count(other => other["SellerId"] == row["SellerId"]) == 1)
            .Select(row => row["SellerId"]!).ToArray();
    }

    public Task<LazadaToken> Exchange(string sellerId, string code, CancellationToken ct) =>
        Token(sellerId, "/auth/token/create", "code", code, ct);

    public Task<LazadaToken> Refresh(string sellerId, string token, CancellationToken ct) =>
        Token(sellerId, "/auth/token/refresh", "refresh_token", token, ct);

    private async Task<LazadaToken> Token(string sellerId, string path, string field, string value, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["app_key"] = AppKey, ["timestamp"] = now.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
            ["sign_method"] = "sha256", [field] = value
        };
        var canonical = new StringBuilder(path);
        foreach (var (key, entry) in parameters) canonical.Append(key).Append(entry);
        parameters["sign"] = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(config[Section + ":AppSecret"]!),
            Encoding.UTF8.GetBytes(canonical.ToString())));

        try
        {
            using var payload = new FormUrlEncodedContent(parameters);
            using var reply = await http.PostAsync(Origin + "/rest" + path, payload, ct);
            if (!reply.IsSuccessStatusCode) throw new LazadaAuthorizationException("Lazada could not complete authorization. Obtain a fresh code if needed.");
            using var json = JsonDocument.Parse(await reply.Content.ReadAsStreamAsync(ct));
            var root = json.RootElement;
            if (Scalar(root, "code") != "0") throw new LazadaAuthorizationException("Lazada declined authorization. Check the app and use a fresh authorization code.");
            if (!string.Equals(Scalar(root, "country"), "ph", StringComparison.OrdinalIgnoreCase) ||
                !(root.TryGetProperty("country_user_info", out var countries) || root.TryGetProperty("country_user_info_list", out countries)) ||
                countries.ValueKind != JsonValueKind.Array ||
                countries.GetArrayLength() != 1 || !string.Equals(Scalar(countries[0], "country"), "ph", StringComparison.OrdinalIgnoreCase) ||
                Scalar(countries[0], "seller_id") != sellerId)
                throw new LazadaAuthorizationException("Lazada did not confirm the assigned Philippine seller account.");

            var access = Scalar(root, "access_token");
            if (!IsToken(access) || !Seconds(root, "expires_in", out var expires) || expires == 0)
                throw new LazadaAuthorizationException("Lazada returned incomplete authorization data.");
            var refresh = Scalar(root, "refresh_token");
            var canRefresh = Seconds(root, "refresh_expires_in", out var refreshExpiry) && refreshExpiry > 0 && IsToken(refresh);
            return new(access!, now.AddSeconds(expires), canRefresh ? refresh : null,
                canRefresh ? now.AddSeconds(refreshExpiry) : null);
        }
        catch (Exception error) when (!ct.IsCancellationRequested && error is HttpRequestException or IOException or OperationCanceledException or JsonException or InvalidOperationException)
        { throw new LazadaAuthorizationException("Lazada authorization is temporarily unavailable. Start again with a fresh code if the previous one was used."); }
    }

    internal static bool IsToken(string? value) => value is { Length: > 0 and <= 2048 } && value.All(c => char.IsAscii(c) && !char.IsControl(c) && !char.IsWhiteSpace(c));
    private static bool IsSellerId(string? value) => value is { Length: > 0 and <= 30 } && value.All(char.IsAsciiDigit);
    private static bool Seconds(JsonElement data, string name, out long value) =>
        long.TryParse(Scalar(data, name), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value is >= 0 and <= 315_576_000;
    private static string? Scalar(JsonElement row, string name) => row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value)
        ? value.ValueKind switch { JsonValueKind.String => value.GetString(), JsonValueKind.Number => value.GetRawText(), _ => null } : null;
}
