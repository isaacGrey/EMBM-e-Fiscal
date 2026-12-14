using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Embm.EFiscal.AccountingSuite;

internal sealed record BridgeConfiguration(Uri Server, Guid Registration, Uri Provider, Guid Resource, Guid Anchor,
    string User, string Password, Guid? CreditAnchor = null);

internal sealed class BridgeState : IDisposable
{
    private readonly string directory;
    private readonly FileStream processLock;
    private readonly string configurationPath;
    private readonly string sequencePath;
    public ECDsaCng Key { get; }
    public bool Configured => File.Exists(configurationPath);

    public BridgeState(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            throw new BridgeError("Use an absolute directory on a local drive.");
        directory = Directory.CreateDirectory(path).FullName.TrimEnd(Path.DirectorySeparatorChar);
        configurationPath = Path.Combine(directory, "bridge.protected");
        sequencePath = Path.Combine(directory, "sequence");
        // One process owns the local sequence and provider connection at a time.
        processLock = new FileStream(Path.Combine(directory, "bridge.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            var name = "EMBM eFiscal AccountingSuite " + BridgeProtocol.Fingerprint(Encoding.UTF8.GetBytes(directory.ToUpperInvariant()));
            if (Configured && !CngKey.Exists(name)) throw new BridgeError("The bridge key is missing. Re-enroll in a new state directory.");
            using var key = CngKey.Exists(name) ? CngKey.Open(name) : CngKey.Create(CngAlgorithm.ECDsaP256, name,
                new CngKeyCreationParameters { ExportPolicy = CngExportPolicies.None, KeyUsage = CngKeyUsages.Signing });
            Key = new ECDsaCng(key);
        }
        catch
        {
            processLock.Dispose();
            throw;
        }
    }

    public static Uri Address(string value, bool provider)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new BridgeError("Supply an absolute service address without credentials, query or fragment.");
        var loopback = IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip);
        if (provider ? !loopback || uri.Scheme is not ("http" or "https") :
            uri.AbsolutePath != "/" || (uri.Scheme != "https" && !(uri.Scheme == "http" && loopback)))
            throw new BridgeError("Use a loopback provider publication and an HTTPS eFiscal origin or loopback development origin.");
        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
    }

    public void Configure(BridgeConfiguration settings)
    {
        Save(sequencePath, "0"u8);
        SaveConfiguration(settings);
    }

    public void SetInvoiceControl(Guid anchor) => SaveConfiguration(Read() with { Anchor = anchor });

    private void SaveConfiguration(BridgeConfiguration settings)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(settings, BridgeProtocol.Json);
        try
        {
            Save(configurationPath, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public BridgeConfiguration Read()
    {
        if (!Configured) throw new BridgeError("Configure the local bridge first.");
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(configurationPath), null, DataProtectionScope.CurrentUser);
        try
        {
            return JsonSerializer.Deserialize<BridgeConfiguration>(bytes, BridgeProtocol.Json)
                ?? throw new BridgeError("The bridge configuration is unavailable.");
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public long NextSequence()
    {
        var sequence = checked(long.Parse(File.ReadAllText(sequencePath), CultureInfo.InvariantCulture) + 1);
        Save(sequencePath, Encoding.ASCII.GetBytes(sequence.ToString(CultureInfo.InvariantCulture)));
        return sequence;
    }

    public void RecordPermit(SuiteTask task, string step) => Save(Path.Combine(directory, "last-write-permit"),
        JsonSerializer.SerializeToUtf8Bytes(new { task.Id, task.Lease, step }, BridgeProtocol.Json));

    private static void Save(string destination, ReadOnlySpan<byte> data)
    {
        var staging = destination + ".tmp";
        using (var file = new FileStream(staging, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            file.Write(data);
            file.Flush(flushToDisk: true);
        }
        File.Move(staging, destination, overwrite: true);
    }

    public void Dispose()
    {
        Key.Dispose();
        processLock.Dispose();
    }
}
