using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Connect;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MimeKit;

namespace Embm.EFiscal.Api.Modules.CompanyConfiguration;

internal sealed class CompanySmtpCredential
{
    public Guid SubscriberId { get; set; }
    public Guid CompanyId { get; set; }
    public int SenderRevision { get; set; }
    public string ProtectedCredentials { get; set; } = "";
    public DateTimeOffset? VerifiedAt { get; set; }
}

internal sealed record SmtpCredentials(string Username, string Password);
internal sealed record CompanySmtpRelay(string Host, int Port, string Sender);
internal delegate Task CompanySmtpSubmission(SenderProfile profile, SmtpCredentials credentials, MimeMessage? message, CancellationToken ct);

internal sealed class CompanySmtp(EfiscalDbContext db, IConfiguration configuration, IDataProtectionProvider protection, CompanySmtpSubmission submit)
{
    internal static void Configure(ModelBuilder model)
    {
        var table = model.Entity<CompanySmtpCredential>().ToTable("CompanySmtpCredentials");
        table.HasKey(x => new { x.SubscriberId, x.CompanyId, x.SenderRevision });
        table.HasOne<Tenants.Company>().WithMany().HasForeignKey(x => new { x.SubscriberId, x.CompanyId })
            .HasPrincipalKey(x => new { x.SubscriberId, x.Id });
    }

    private IDataProtector Protector(Guid subscriber, Guid company, int revision) =>
        protection.CreateProtector("CompanySmtp.v1", subscriber.ToString("N"), company.ToString("N"), revision.ToString());

    internal CompanySmtpRelay[] Relays(Guid company) => configuration.GetSection("CompanySmtp:ApprovedRelays").GetChildren()
        .Where(relay => Guid.TryParse(relay["Company"], out var allowed) && allowed == company)
        .Select(relay => new CompanySmtpRelay(relay["Host"]?.Trim().ToLowerInvariant() ?? "", relay.GetValue<int>("Port"),
            relay["Sender"]?.Trim() ?? ""))
        .Where(relay => relay.Port is 465 or 587 && !string.IsNullOrWhiteSpace(relay.Host) && TemplateRules.Mailbox(relay.Sender))
        .Distinct().ToArray();

    internal bool Approved(Guid company, SenderProfile profile) => profile is { Provider: "custom-smtp", Authentication: "password" } &&
        TemplateRules.ValidateSender(profile) is null && Relays(company).Any(relay =>
            string.Equals(relay.Host, profile.SmtpHost, StringComparison.OrdinalIgnoreCase) && relay.Port == profile.SmtpPort &&
            string.Equals(relay.Sender, profile.SenderEmail, StringComparison.OrdinalIgnoreCase));

    internal Task<CompanySmtpCredential?> Find(Guid subscriber, Guid company, int revision, CancellationToken ct) =>
        db.Set<CompanySmtpCredential>().SingleOrDefaultAsync(x => x.SubscriberId == subscriber &&
            x.CompanyId == company && x.SenderRevision == revision, ct);

    internal SmtpCredentials Read(CompanySmtpCredential row) => JsonSerializer.Deserialize<SmtpCredentials>(
        Protector(row.SubscriberId, row.CompanyId, row.SenderRevision).Unprotect(row.ProtectedCredentials))!;

    internal void Save(Guid subscriber, Guid company, int revision, SmtpCredentials value, DateTimeOffset? verifiedAt)
    {
        db.Add(new CompanySmtpCredential
        {
            SubscriberId = subscriber, CompanyId = company, SenderRevision = revision, VerifiedAt = verifiedAt,
            ProtectedCredentials = Protector(subscriber, company, revision).Protect(JsonSerializer.Serialize(value))
        });
    }

    internal async Task<bool> Ready(Guid subscriber, Guid company, int? revision, SenderProfile? profile, CancellationToken ct) =>
        revision is int version && profile is not null && Approved(company, profile) &&
        await Find(subscriber, company, version, ct) is { VerifiedAt: not null };

    internal Task Submit(Guid company, SenderProfile profile, SmtpCredentials credentials, MimeMessage? message, CancellationToken ct)
    {
        if (!Approved(company, profile)) throw new InvalidOperationException("This company SMTP relay is unavailable.");
        return submit(profile, credentials, message, ct);
    }

    internal static async Task SubmitToRelay(SenderProfile profile, SmtpCredentials credentials, MimeMessage? message, CancellationToken ct)
    {
        using var client = new SmtpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var socket = await OpenRelaySocket(profile.SmtpHost!, profile.SmtpPort!.Value, timeout.Token);
        await client.ConnectAsync(socket, profile.SmtpHost!, profile.SmtpPort.Value,
            profile.TlsMode == "implicit-tls" ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, timeout.Token);
        await client.AuthenticateAsync(credentials.Username, credentials.Password, timeout.Token);
        if (message is not null) await client.SendAsync(message, timeout.Token);
    }

    internal static async Task<Socket> OpenRelaySocket(string host, int port, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(host, ct);
        if (addresses.Length == 0 || addresses.Any(address => !ControlledExecution.PublicAddress(address)))
            throw new InvalidOperationException("The SMTP relay did not resolve to public addresses.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(addresses, port, ct);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
