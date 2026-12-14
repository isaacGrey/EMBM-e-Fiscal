using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;

namespace Embm.EFiscal.AccountingSuite;

internal sealed class ReadOnlyBridge(BridgeState state) : IDisposable
{
    private const int MetadataLimit = 8 * 1024 * 1024;
    private readonly BridgeConfiguration settings = state.Read();
    private readonly HttpClient server = Client(48_000);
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
        SuiteInvoiceReferences? references = null;
        try { (resource, references) = await Observe(ct); }
        catch (Exception error) when (!ct.IsCancellationRequested &&
            error is HttpRequestException or TaskCanceledException or JsonException or XmlException or BridgeError)
        {
            Console.Error.WriteLine("The approved provider publication is unavailable or its readback failed.");
        }
        var creditVerified = references is not null && await VerifyCreditControl(references, ct);
        await Send("heartbeat", BridgeProtocol.Heartbeat, null, null, resource, ct, references, creditVerified);
        if (references is not null) await Synchronize(ct);
    }

    private async Task<(BridgeResource, SuiteInvoiceReferences?)> Observe(CancellationToken ct)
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
        var anchorPath = $"Document_SalesInvoice(guid'{settings.Anchor:D}')?$format=json";
        using var row = JsonDocument.Parse(await Read(anchorPath, "application/json", ct));
        var value = row.RootElement;
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("d", out var wrapper)) value = wrapper;
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("Ref_Key", out var key) ||
            key.ValueKind != JsonValueKind.String || !key.TryGetGuid(out var id) || id != settings.Anchor)
            throw new BridgeError("The configured synthetic invoice could not be verified.");
        return (new(settings.Resource, BridgeProtocol.Fingerprint(metadata)), AnchorReferences(value));
    }

    private static SuiteInvoiceReferences? AnchorReferences(JsonElement value)
    {
        if (!value.TryGetProperty("Posted", out var posted) || posted.ValueKind != JsonValueKind.True ||
            !value.TryGetProperty("LineItems", out var lines) || lines.ValueKind != JsonValueKind.Array || lines.GetArrayLength() != 1 ||
            !value.TryGetProperty("Taxes", out var taxes) || taxes.ValueKind != JsonValueKind.Array) return null;
        var vat = taxes.EnumerateArray().Where(x => Number(x, "BaseAmount") is > 0m &&
            Number(x, "Amount") == decimal.Round(Number(x, "BaseAmount")!.Value * .12m, 2, MidpointRounding.AwayFromZero)).ToArray();
        if (vat.Length != 1) return null;
        var line = lines[0];
        var references = new SuiteInvoiceReferences(Key(value, "Company_Key"), Key(value, "BillTo_Key"), Key(value, "ShipTo_Key"),
            Key(value, "Currency_Key"), Key(value, "ARAccount_Key"), Key(value, "Terms_Key"), Key(value, "Location_Key"),
            Key(line, "Product_Key"), Key(line, "UnitSet_Key"), Key(line, "Unit_Key"), Key(vat[0], "Tax_Key"), Key(vat[0], "Rate_Key"));
        var headerClass = Key(value, "Class_Key");
        var lineClass = Key(line, "Class_Key");
        return references.Complete ? references with
        {
            HeaderClass = headerClass == Guid.Empty ? null : headerClass,
            LineClass = lineClass == Guid.Empty ? null : lineClass
        } : null;
    }

    private async Task<bool> VerifyCreditControl(SuiteInvoiceReferences references, CancellationToken ct)
    {
        if (settings.CreditAnchor is not Guid key) return false;
        try
        {
            using var control = JsonDocument.Parse(await Read($"Document_SalesReturn(guid'{key:D}')?$format=json", "application/json", ct));
            var row = control.RootElement;
            if (row.TryGetProperty("d", out var wrapper)) row = wrapper;
            return Key(row, "Ref_Key") == key && row.TryGetProperty("Posted", out var posted) &&
                posted.ValueKind == JsonValueKind.True && Value(row, "ReturnType") == "CreditMemo" &&
                Value(row, "ParentDocument_Type") == "StandardODATA.Document_SalesInvoice" &&
                Key(row, "ParentDocument") != Guid.Empty && Key(row, "Company_Key") == references.Customer &&
                Key(row, "ARAccount_Key") == references.ArAccount && Key(row, "Currency_Key") == references.Currency &&
                Key(row, "ShipFrom_Key") == references.ShipTo &&
                row.TryGetProperty("LineItems", out var lines) && lines.ValueKind == JsonValueKind.Array && lines.GetArrayLength() == 1 &&
                Key(lines[0], "Product_Key") == references.Product && Key(lines[0], "Unit_Key") == references.Unit &&
                Key(lines[0], "Invoice_Key") == Key(row, "ParentDocument") && Key(lines[0], "InvoiceLineID") != Guid.Empty;
        }
        catch (Exception error) when (!ct.IsCancellationRequested &&
            error is HttpRequestException or TaskCanceledException or JsonException or BridgeError)
        {
            return false;
        }
    }

    private async Task Synchronize(CancellationToken ct)
    {
        using var response = await Request("claim", BridgeProtocol.Claim, null, null, null, null, null, ct);
        if ((int)response.StatusCode is 204 or 409) return;
        RequireSuccess(response, "Accounting job claim");
        var task = await response.Content.ReadFromJsonAsync<SuiteTask>(BridgeProtocol.Json, ct)
            ?? throw new BridgeError("eFiscal returned an invalid accounting job.");
        if (!BridgeProtocol.SupportsEntity(task.Entity) || task.Payload.ValueKind != JsonValueKind.Object)
            throw new BridgeError("The accounting job has an unsupported provider operation.");

        SuiteObservation observation;
        try
        {
            observation = await Lookup(task, ct);
            var step = task.Stage == "New" && observation.Outcome == "Missing" ? "Create" :
                task.Stage == "Draft" && observation is { Outcome: "Found", Posted: false, Values: { } values } &&
                observation.Key == task.DraftKey && SuiteReadback.Matches(task.Payload, values) ? "Post" : null;
            if (step is not null)
            {
                using var permit = await Request("permit", BridgeProtocol.Permit, null, null, null, null,
                    new SuiteAction(task.Id, task.Lease, step), ct);
                RequireSuccess(permit, "Accounting write authorization");
                state.RecordPermit(task, step);
                // Read back after every response, including a timeout or provider error.
                try { await Write(task, step, ct); }
                catch (Exception error) when (!ct.IsCancellationRequested && error is HttpRequestException or TaskCanceledException or BridgeError)
                { Console.Error.WriteLine(error is BridgeError ? error.Message : "AccountingSuite write response was unavailable."); }
                observation = await Lookup(task, ct);
            }
        }
        catch (Exception error) when (!ct.IsCancellationRequested && error is HttpRequestException or TaskCanceledException or JsonException or BridgeError)
        {
            observation = new("Unavailable");
        }
        using var result = await Request("result", BridgeProtocol.Result, null, null, null, null,
            new SuiteAction(task.Id, task.Lease, "Readback", observation), ct);
        RequireSuccess(result, "Accounting result");
    }

    private async Task<SuiteObservation> Lookup(SuiteTask task, CancellationToken ct)
    {
        var credit = task.Entity == "Document_SalesReturn";
        var marker = task.Payload.TryGetProperty("RefNum", out var field) ? field.GetString() : null;
        var memo = task.Payload.GetProperty("Memo").GetString();
        const string prefix = "EMBM eFiscal:";
        if (memo is not { Length: 45 } || !memo.StartsWith(prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(memo[prefix.Length..], "N", out _) ||
            (!credit && (marker is not { Length: 20 } || !memo.AsSpan(prefix.Length, 20).SequenceEqual(marker))))
            throw new BridgeError("eFiscal returned an invalid accounting source identity.");
        // SalesReturn fills RefNum from its own document workflow. The full memo stays writable.
        var filter = Uri.EscapeDataString(credit ? $"Memo eq '{memo}'" : $"RefNum eq '{marker}'");
        using var data = JsonDocument.Parse(await Read($"{task.Entity}?$filter={filter}&$top=2&$format=json", "application/json", ct));
        var rows = data.RootElement.GetProperty("value").EnumerateArray().ToArray();
        if (rows.Length == 0) return new("Missing");
        if (rows.Length != 1 || !rows[0].TryGetProperty("Memo", out var actualMemo) || memo != actualMemo.GetString())
            return new("Conflict");
        var summary = rows[0];
        var key = Key(summary, "Ref_Key");
        if (key == Guid.Empty || (task.DraftKey.HasValue && task.DraftKey != key)) return new("Conflict");
        using var matched = JsonDocument.Parse(await Read($"{task.Entity}(guid'{key:D}')?$format=json", "application/json", ct));
        var row = matched.RootElement;
        if (row.TryGetProperty("d", out var wrapper)) row = wrapper;
        if (Key(row, "Ref_Key") != key || Value(row, "Memo") != memo || (!credit && Value(row, "RefNum") != marker) ||
            !row.TryGetProperty("DeletionMark", out var deleted) || deleted.ValueKind != JsonValueKind.False ||
            !row.TryGetProperty("Posted", out var posted) || posted.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return new("Conflict");
        return new("Found", key, Value(row, "Number"), posted.GetBoolean(),
            JsonSerializer.SerializeToElement(SelectReadback(task.Payload, row), BridgeProtocol.Json));
    }

    private static JsonNode? SelectReadback(JsonElement expected, JsonElement actual)
    {
        if (expected.ValueKind == JsonValueKind.Object && actual.ValueKind == JsonValueKind.Object)
        {
            var selected = new JsonObject();
            foreach (var field in expected.EnumerateObject())
                if (actual.TryGetProperty(field.Name, out var value))
                    selected[field.Name] = SelectReadback(field.Value, value);
            return selected;
        }
        if (expected.ValueKind == JsonValueKind.Array && actual.ValueKind == JsonValueKind.Array)
        {
            if (expected.GetArrayLength() != actual.GetArrayLength()) return null;
            return new JsonArray(expected.EnumerateArray().Zip(actual.EnumerateArray(),
                (left, right) => SelectReadback(left, right)).ToArray());
        }
        return JsonNode.Parse(actual.GetRawText());
    }

    private async Task Write(SuiteTask task, string step, CancellationToken ct)
    {
        var relative = step == "Create" ? task.Entity :
            $"{task.Entity}(guid'{task.DraftKey:D}')/Post?PostingModeOperational=false";
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(settings.Provider, relative));
        AuthenticateProvider(request, "application/json");
        request.Content = new ByteArrayContent(step == "Create" ? Encoding.UTF8.GetBytes(task.Payload.GetRawText()) : []);
        if (step == "Create") request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=utf-8");
        using var response = await provider.SendAsync(request, ct);
        RequireSuccess(response, "Provider write");
    }

    private async Task<byte[]> Read(string relative, string contentType, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(settings.Provider, relative));
        AuthenticateProvider(request, contentType);
        using var response = await provider.SendAsync(request, ct);
        RequireSuccess(response, "Provider read");
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private void AuthenticateProvider(HttpRequestMessage request, string contentType)
    {
        request.Headers.Accept.ParseAdd(contentType);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(settings.User + ":" + settings.Password)));
    }

    private async Task Send(string route, string operation, string? challenge, string? key, BridgeResource? resource, CancellationToken ct,
        SuiteInvoiceReferences? references = null, bool creditVerified = false)
    {
        using var response = await Request(route, operation, challenge, key, resource, references, null, ct, creditVerified);
        RequireSuccess(response, "Bridge " + route);
        var status = (await response.Content.ReadFromJsonAsync<BridgeStatus>(BridgeProtocol.Json, ct))?.Status;
        Console.WriteLine(status ?? "Bridge request accepted.");
    }

    private Task<HttpResponseMessage> Request(string route, string operation, string? challenge, string? key, BridgeResource? resource,
        SuiteInvoiceReferences? references, SuiteAction? action, CancellationToken ct, bool creditVerified = false)
    {
        var message = new BridgeMessage(settings.Registration, operation, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), state.NextSequence(),
            BridgeProtocol.AgentVersion, BridgeProtocol.AdapterVersion, challenge, key, resource, references, action, creditVerified);
        return server.PostAsJsonAsync(Endpoint(route), BridgeProtocol.Sign(state.Key, message), BridgeProtocol.Json, ct);
    }

    private static Guid Key(JsonElement row, string name) => row.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var key) ? key : Guid.Empty;

    private static decimal? Number(JsonElement row, string name) => row.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var amount) ? amount : null;

    private static string? Value(JsonElement row, string name) => row.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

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
