using System.Security.Cryptography;
using System.Text.Json;

namespace Embm.EFiscal.AccountingSuite;

internal sealed record BridgeResource(Guid ResourceId, string Schema);
internal sealed record BridgeMessage(Guid RegistrationId, string Operation, long Timestamp, long Sequence,
    string AgentVersion, string AdapterVersion, string? Challenge, string? PublicKey, BridgeResource? Resource);
internal sealed record BridgeProof(string Payload, string Signature);

internal static class BridgeProtocol
{
    public const string Route = "/api/bridge/accountingsuite/v1/registrations";
    public const string Enroll = "accountingsuite/v1/enroll";
    public const string Heartbeat = "accountingsuite/v1/heartbeat";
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
