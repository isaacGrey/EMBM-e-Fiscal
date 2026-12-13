using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace Embm.EFiscal.AccountingSuite;

internal sealed class ReadOnlyBridge(BridgeState state) : IDisposable
{
    private const int MetadataLimit = 8 * 1024 * 1024;
    private readonly BridgeConfiguration settings = state.Read();
    private readonly HttpClient server = Client(4096);
    private readonly HttpClient provider = Client(MetadataLimit);

    public async Task Enroll(CancellationToken ct)
    {
        using var response = await server.PostAsync(Endpoint("challenge"), null, ct);
        RequireSuccess(response, "Enrollment challenge");
        var challenge = (await response.Content.ReadFromJsonAsync<EnrollmentChallenge>(BridgeProtocol.Json, ct))?.Challenge
            ?? throw new BridgeError("eFiscal returned an invalid enrollment challenge.");
        await Send("enroll", BridgeProtocol.Enroll, challenge, Convert.ToBase64String(state.Key.ExportSubjectPublicKeyInfo()), null, ct);
    }

    public async Task Heartbeat(CancellationToken ct)
    {
        BridgeResource? resource = null;
        try { resource = await Observe(ct); }
        catch (Exception error) when (!ct.IsCancellationRequested &&
            error is HttpRequestException or TaskCanceledException or JsonException or XmlException or BridgeError)
        {
            Console.Error.WriteLine("The approved provider publication is unavailable or its readback failed.");
        }
        await Send("heartbeat", BridgeProtocol.Heartbeat, null, null, resource, ct);
    }

    private async Task<BridgeResource> Observe(CancellationToken ct)
    {
        var metadata = await Read("$metadata", "application/xml", ct);
        var schema = new XmlDocument { XmlResolver = null };
        using var stream = new MemoryStream(metadata);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MetadataLimit
        });
        schema.Load(reader);
        if (schema.SelectSingleNode("/*[local-name()='Edmx']/*[local-name()='DataServices']/*[local-name()='Schema']/*[local-name()='EntityContainer']/*[local-name()='EntitySet' and @Name='Document_SalesInvoice']") is null)
            throw new BridgeError("The publication does not expose the Sales Invoice collection.");
        var anchorPath = $"Document_SalesInvoice(guid'{settings.Anchor:D}')?$select=Ref_Key&$format=json";
        using var row = JsonDocument.Parse(await Read(anchorPath, "application/json", ct));
        var value = row.RootElement;
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("d", out var wrapper)) value = wrapper;
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("Ref_Key", out var key) ||
            key.ValueKind != JsonValueKind.String || !key.TryGetGuid(out var id) || id != settings.Anchor)
            throw new BridgeError("The configured synthetic invoice could not be verified.");
        return new(settings.Resource, BridgeProtocol.Fingerprint(metadata));
    }

    private async Task<byte[]> Read(string relative, string contentType, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(settings.Provider, relative));
        request.Headers.Accept.ParseAdd(contentType);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(settings.User + ":" + settings.Password)));
        using var response = await provider.SendAsync(request, ct);
        RequireSuccess(response, "Provider read");
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private async Task Send(string route, string operation, string? challenge, string? key, BridgeResource? resource, CancellationToken ct)
    {
        var message = new BridgeMessage(settings.Registration, operation, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), state.NextSequence(),
            BridgeProtocol.AgentVersion, BridgeProtocol.AdapterVersion, challenge, key, resource);
        using var response = await server.PostAsJsonAsync(Endpoint(route), BridgeProtocol.Sign(state.Key, message), BridgeProtocol.Json, ct);
        RequireSuccess(response, "Bridge " + route);
        var status = (await response.Content.ReadFromJsonAsync<BridgeStatus>(BridgeProtocol.Json, ct))?.Status;
        Console.WriteLine(status ?? "Bridge request accepted.");
    }

    private Uri Endpoint(string action) => new(settings.Server, $"{BridgeProtocol.Route}/{settings.Registration:D}/{action}");

    private static HttpClient Client(int maxBuffer) => new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false
    }) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = maxBuffer };

    private static void RequireSuccess(HttpResponseMessage response, string action)
    {
        if (!response.IsSuccessStatusCode) throw new BridgeError($"{action} returned HTTP {(int)response.StatusCode}.");
    }

    public void Dispose()
    {
        server.Dispose();
        provider.Dispose();
    }

    private sealed record EnrollmentChallenge(string Challenge);
    private sealed record BridgeStatus(string Status);
}
