using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Embm.EFiscal.AccountingSuite;

internal sealed record BridgeResource(Guid ResourceId, string Schema);
internal sealed record SuiteInvoiceReferences(Guid Customer, Guid BillTo, Guid ShipTo, Guid Currency, Guid ArAccount,
    Guid Terms, Guid Location, Guid Product, Guid UnitSet, Guid Unit, Guid Tax, Guid TaxRate,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? HeaderClass = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? LineClass = null)
{
    [JsonIgnore]
    public bool HasClass => HeaderClass.HasValue || LineClass.HasValue;

    public bool Complete => new[] { Customer, BillTo, ShipTo, Currency, ArAccount, Terms, Location,
        Product, UnitSet, Unit, Tax, TaxRate }.All(x => x != Guid.Empty);
}
internal sealed record SuiteInvoiceMapping(Guid CustomerId, Guid ItemId, Guid UnitId, Guid BranchId, SuiteInvoiceReferences References, Guid? ClassId = null);
internal sealed record SuiteReferenceObservation(SuiteInvoiceReferences Invoice, bool CreditMemo);
internal sealed record SuiteTask(Guid Id, Guid Lease, string Stage, Guid? DraftKey, string Entity, JsonElement Payload);
internal sealed record SuiteAction(Guid Id, Guid Lease, string Step, SuiteObservation? Observation = null);
internal sealed record SuiteObservation(string Outcome, Guid? Key = null, string? Number = null,
    bool Posted = false, JsonElement? Values = null);
internal sealed record BridgeMessage(Guid RegistrationId, string Operation, long Timestamp, long Sequence,
    string AgentVersion, string AdapterVersion, string? Challenge, string? PublicKey, BridgeResource? Resource,
    SuiteInvoiceReferences? InvoiceReferences = null, SuiteAction? Action = null, bool CreditPostingVerified = false);
internal sealed record BridgeProof(string Payload, string Signature);

internal static class BridgeProtocol
{
    public const string Route = "/api/bridge/accountingsuite/v1/registrations";
    public const string Enroll = "accountingsuite/v1/enroll";
    public const string Heartbeat = "accountingsuite/v1/heartbeat";
    public const string Claim = "accountingsuite/v1/claim";
    public const string Permit = "accountingsuite/v1/permit";
    public const string Result = "accountingsuite/v1/result";
    public static string? Entity(string documentType) => documentType switch
    {
        "SalesInvoice" => "Document_SalesInvoice",
        "SalesOrder" => "Document_SalesOrder",
        "CreditMemo" => "Document_SalesReturn",
        _ => null
    };
    public static bool SupportsEntity(string entity) => entity is "Document_SalesInvoice" or "Document_SalesOrder" or "Document_SalesReturn";
    public const string AgentVersion = "1.0";
    public const string AdapterVersion = "1";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static BridgeProof Sign(ECDsa key, BridgeMessage message)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(message, Json);
        var signature = key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return new(Convert.ToBase64String(data), Convert.ToBase64String(signature));
    }

    public static string Fingerprint(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
}
