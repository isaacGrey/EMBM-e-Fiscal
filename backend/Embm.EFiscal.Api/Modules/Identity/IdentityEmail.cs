using System.Text.Json;

namespace Embm.EFiscal.Api.Modules.Identity;

public interface IIdentityEmail
{
    bool Available { get; }
    Task SendAsync(string recipient, string subject, string path, string token, CancellationToken ct, string? body = null);
}

internal sealed class IdentityEmail(DevelopmentMailPolicy policy, IConfiguration config, ILogger<IdentityEmail> logger) : IIdentityEmail
{
    private readonly Uri? origin = policy.PublicOrigin(config["Identity:PublicOrigin"] ?? "http://127.0.0.1:5173");
    public bool Available => policy.Available && origin is not null;

    public async Task SendAsync(string recipient, string subject, string path, string token, CancellationToken ct, string? body = null)
    {
        if (!Available) throw new InvalidOperationException("No identity email provider is configured.");
        var url = new Uri(origin!, path + "#token=" + Uri.EscapeDataString(token));
        var directory = Path.GetFullPath(config["Identity:DevelopmentMailbox"]!);
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, $"{DateTimeOffset.UtcNow:yyyyMMddHHmmssfffffff}-{Guid.NewGuid():N}.json");
        var temporary = file + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(new { recipient, subject, senderName = "EMBM EFiscal powered by AccountingSuite", url = url.AbsoluteUri, body }), ct);
            File.Move(temporary, file);
        }
        catch (IOException)
        {
            // The user can request a new message. Keep the delivery failure free of addresses and secrets.
            logger.LogError("Development identity email could not be written.");
        }
    }
}
