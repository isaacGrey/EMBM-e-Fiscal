using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Embm.EFiscal.Api.Modules.Tenants;

internal sealed class ConnectionRequestNotifier(IConfiguration config, IWebHostEnvironment env, EfiscalDbContext db,
    DevelopmentMailPolicy mail, IDataProtectionProvider protection)
{
    private readonly string? developmentMailbox = config["ClientIntake:DevelopmentMailbox"];
    private readonly string? approvedMailbox = OfficialEmail.Address(config["ClientIntake:Mailbox"]);
    private readonly OfficialRelay[] approvedRelays = Approved(config.GetSection("ClientIntake:Smtp"));
    private readonly bool trialSmtpTest = env.IsDevelopment() && config.GetValue<bool>("ClientIntake:Smtp:EnableDevelopmentTest");
    private readonly Uri? origin = env.IsDevelopment() ? mail.PublicOrigin(config["ClientIntake:PublicOrigin"]) : PublicOrigin(config["ClientIntake:PublicOrigin"]);
    private readonly IDataProtector profileProtector = protection.CreateProtector("OfficialEmail.SmtpProfile.v1",
        env.IsDevelopment() ? "Development" : "Production");

    private static OfficialRelay[] Approved(IConfiguration section) =>
        section.GetSection("ApprovedRelays").GetChildren().Prepend(section)
            .Select(entry => new { Host = entry["Host"]?.Trim().ToLowerInvariant(), Port = entry.GetValue("Port", 587), Sender = OfficialEmail.Address(entry["Sender"]) })
            .Where(entry => entry.Host is not null && Uri.CheckHostName(entry.Host) != UriHostNameType.Unknown &&
                entry.Port is > 0 and <= 65535 && entry.Sender is not null)
            .Select(entry => new OfficialRelay(entry.Host!, entry.Port, entry.Sender!.ToLowerInvariant()))
            .Distinct().ToArray();

    internal OfficialRelay? FindRelay(string? host, int? port, string? sender) =>
        approvedRelays.FirstOrDefault(relay => relay.Port == port && relay.Host.Equals(host, StringComparison.OrdinalIgnoreCase) &&
            relay.Sender.Equals(sender, StringComparison.OrdinalIgnoreCase));

    internal ProtectedOfficialRelay? Profile(string? saved)
    {
        if (saved is not null && approvedRelays.Length != 0)
        {
            var relay = JsonSerializer.Deserialize<ProtectedOfficialRelay>(profileProtector.Unprotect(saved))!;
            if (FindRelay(relay.Host, relay.Port, relay.Sender) is { } known)
                return new(known.Host, known.Port, known.Sender, relay.Profile);
            return null;
        }
        if (approvedRelays.FirstOrDefault() is not { } fallback) return null;
        return new(fallback.Host, fallback.Port, fallback.Sender, new(config["ClientIntake:Smtp:Username"], config["ClientIntake:Smtp:Password"]));
    }

    internal string ProtectProfile(ProtectedOfficialRelay profile) =>
        profileProtector.Protect(JsonSerializer.Serialize(profile));

    private Task<OfficialEmailSettings?> Saved(CancellationToken ct) => db.Set<OfficialEmailSettings>().AsNoTracking()
        .SingleOrDefaultAsync(x => x.DevelopmentFixture == env.IsDevelopment(), ct);

    internal async Task<OfficialEmailView> Settings(CancellationToken ct)
    {
        var development = env.IsDevelopment();
        var saved = await Saved(ct);
        var email = saved?.Email ?? approvedMailbox;
        var relay = Profile(saved?.SmtpProfile);
        var localTest = development && !trialSmtpTest;
        return new(email, saved?.Revision ?? 0, CanDeliver(email, relay, development), development,
            relay?.Host, relay?.Port ?? 587, relay?.Sender, relay?.Profile.Username, !string.IsNullOrEmpty(relay?.Profile.Password),
            CanDeliver(email, relay, localTest), localTest ? "LocalMailbox" : "Smtp", approvedRelays);
    }

    private bool CanDeliver(string? email, ProtectedOfficialRelay? relay, bool local)
    {
        if (origin is null || email is null) return false;
        if (local)
            return !string.IsNullOrWhiteSpace(developmentMailbox) && mail.AcceptsAddress(email);
        if (relay is null || !string.Equals(email, approvedMailbox, StringComparison.OrdinalIgnoreCase)) return false;
        var hasUsername = !string.IsNullOrWhiteSpace(relay.Profile.Username);
        var hasPassword = !string.IsNullOrEmpty(relay.Profile.Password);
        return env.IsDevelopment()
            ? trialSmtpTest && origin.Scheme == Uri.UriSchemeHttps && mail.AllowsRealAddresses && hasUsername && hasPassword
            : hasUsername == hasPassword;
    }

    internal Task SendTest(string recipient, Guid reference, CancellationToken ct) =>
        Send(recipient, "EMBM eFiscal official email test", $"Official eFiscal notification test.\nTest reference: {reference:D}",
            $"official-email-test-{reference:N}", env.IsDevelopment() && !trialSmtpTest, ct);

    internal bool OnboardingSmtpEnabled => config.GetValue<bool>("ClientIntake:Smtp:EnableOnboardingDelivery") &&
        origin?.Scheme == Uri.UriSchemeHttps && (!env.IsDevelopment() || mail.AllowsRealAddresses);

    internal async Task SendOnboarding(string recipient, string subject, string path, string token, string? body, CancellationToken ct)
    {
        var saved = await Saved(ct);
        var relay = Profile(saved?.SmtpProfile);
        if (!OnboardingSmtpEnabled || OfficialEmail.Address(recipient) is null || approvedMailbox is null ||
            !string.Equals(saved?.Email ?? approvedMailbox, approvedMailbox, StringComparison.OrdinalIgnoreCase) ||
            relay is null || !string.Equals(relay.Sender, approvedMailbox, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(relay.Profile.Username) || string.IsNullOrEmpty(relay.Profile.Password))
            throw new InvalidOperationException("An authenticated official SMTP sender is required.");
        if (path == "/forgot-password" && token.Length == 0 && body is not null)
        {
            await SendSmtp(relay, recipient, subject, RecoveryEmail.Format(origin!, recipient, body).Body, ct);
            return;
        }
        var link = new Uri(origin!, path + "#token=" + Uri.EscapeDataString(token));
        await SendSmtp(relay, recipient, subject, (body ?? "Open the invitation to activate your account.") + "\n\n" + link.AbsoluteUri, ct);
    }

    internal Task SendRequest(string recipient, Guid request, CancellationToken ct)
    {
        var url = new Uri(origin!, "/portal/admin/connection-requests");
        const string subject = "New EMBM eFiscal connection request";
        var body = $"Request reference: {request:D}\nReview and reply from the vendor portal: {url}";
        return Send(recipient, subject, body, $"connection-request-{request:N}", env.IsDevelopment(), ct, url.AbsoluteUri);
    }

    private async Task Send(string recipient, string subject, string body, string file, bool local, CancellationToken ct, string? url = null)
    {
        var saved = await Saved(ct);
        var relay = Profile(saved?.SmtpProfile);
        if (!CanDeliver(recipient, relay, local) || !string.Equals(recipient, saved?.Email ?? approvedMailbox, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Official email delivery is unavailable or the settings changed.");
        if (local)
        {
            Directory.CreateDirectory(developmentMailbox!);
            var path = Path.Combine(developmentMailbox!, file + ".json");
            await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(new { recipient, subject, body, url }), ct);
            File.Move(path + ".tmp", path, overwrite: true);
            return;
        }

        if (relay is null) throw new InvalidOperationException("An approved SMTP relay is required.");
        await SendSmtp(relay, recipient, subject, body, ct);
    }

    private static async Task SendSmtp(ProtectedOfficialRelay relay, string recipient, string subject, string body, CancellationToken ct)
    {
        using var client = new SmtpClient();
        await client.ConnectAsync(relay.Host, relay.Port, relay.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, ct);
        if (!string.IsNullOrWhiteSpace(relay.Profile.Username))
            await client.AuthenticateAsync(relay.Profile.Username, relay.Profile.Password!, ct);
        using var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(relay.Sender));
        message.To.Add(MailboxAddress.Parse(recipient));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };
        await client.SendAsync(message, ct);
    }

    private static Uri? PublicOrigin(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0 && uri.Scheme == Uri.UriSchemeHttps ? uri : null;

}

internal sealed class ConnectionRequestMailWorker(IServiceScopeFactory scopes, IWebHostEnvironment env,
    ILogger<ConnectionRequestMailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                for (var i = 0; i < 10 && await DeliverNext(stoppingToken); i++) { }
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Connection request mail processing could not complete.");
            }
        }
    }

    internal async Task<bool> DeliverNext(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var notifier = scope.ServiceProvider.GetRequiredService<ConnectionRequestNotifier>();
        var settings = await notifier.Settings(ct);
        if (!settings.NotificationReady) return false;
        var db = scope.ServiceProvider.GetRequiredService<EfiscalDbContext>();
        var now = DateTimeOffset.UtcNow;
        var development = env.IsDevelopment();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var request = (await db.Set<ConnectionRequest>().FromSql($"""
            SELECT * FROM "ConnectionRequests"
            WHERE "DevelopmentFixture" = {development} AND "ArchivedAt" IS NULL AND "NotifiedAt" IS NULL AND "NextNotificationAt" <= {now}
            ORDER BY "NextNotificationAt", "Id" LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct)).SingleOrDefault();
        if (request is null) return false;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await notifier.SendRequest(settings.Email!, request.Id, timeout.Token);
            request.NotifiedAt = DateTimeOffset.UtcNow;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            request.NextNotificationAt = DateTimeOffset.UtcNow.AddMinutes(10);
            logger.LogWarning("A connection request email could not be sent. It will be retried.");
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
