using System.Net;
using System.Net.Mail;
using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Identity;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Tenants;

internal sealed class ConnectionRequestNotifier(IConfiguration config, IWebHostEnvironment env, EfiscalDbContext db,
    DevelopmentMailPolicy mail) : IDisposable
{
    private readonly string? developmentMailbox = config["ClientIntake:DevelopmentMailbox"];
    private readonly string? approvedMailbox = OfficialEmail.Address(config["ClientIntake:Mailbox"]);
    private readonly string? sender = OfficialEmail.Address(config["ClientIntake:Smtp:Sender"]);
    private readonly string? host = config["ClientIntake:Smtp:Host"];
    private readonly int port = config.GetValue("ClientIntake:Smtp:Port", 587);
    private readonly Uri? origin = env.IsDevelopment() ? mail.PublicOrigin(config["ClientIntake:PublicOrigin"]) : PublicOrigin(config["ClientIntake:PublicOrigin"]);
    private SmtpClient? client;

    internal async Task<OfficialEmailView> Settings(CancellationToken ct)
    {
        var development = env.IsDevelopment();
        var saved = await db.Set<OfficialEmailSettings>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.DevelopmentFixture == development, ct);
        var email = saved?.Email ?? approvedMailbox;
        return new(email, saved?.Revision ?? 0, CanDeliver(email), development);
    }

    private bool CanDeliver(string? email) => origin is not null && email is not null && (env.IsDevelopment()
        ? !string.IsNullOrWhiteSpace(developmentMailbox) && email.EndsWith(".test", StringComparison.OrdinalIgnoreCase)
        : sender is not null && !string.IsNullOrWhiteSpace(host) && port is > 0 and <= 65535 &&
          string.Equals(email, approvedMailbox, StringComparison.OrdinalIgnoreCase));

    internal Task SendTest(string recipient, Guid reference, CancellationToken ct) =>
        Send(recipient, "EMBM eFiscal official email test", $"Official eFiscal notification test.\nTest reference: {reference:D}",
            $"official-email-test-{reference:N}", ct);

    internal Task SendRequest(string recipient, Guid request, CancellationToken ct)
    {
        var url = new Uri(origin!, "/portal/vendor/connection-requests");
        const string subject = "New EMBM eFiscal connection request";
        var body = $"Request reference: {request:D}\nReview and reply from the vendor portal: {url}";
        return Send(recipient, subject, body, $"connection-request-{request:N}", ct, url.AbsoluteUri);
    }

    private async Task Send(string recipient, string subject, string body, string file, CancellationToken ct, string? url = null)
    {
        if (!CanDeliver(recipient)) throw new InvalidOperationException("Official email delivery is unavailable.");
        if (env.IsDevelopment())
        {
            Directory.CreateDirectory(developmentMailbox!);
            var path = Path.Combine(developmentMailbox!, file + ".json");
            await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(new { recipient, subject, body, url }), ct);
            File.Move(path + ".tmp", path, overwrite: true);
            return;
        }

        client ??= new SmtpClient(host!, port)
        {
            EnableSsl = true,
            UseDefaultCredentials = false,
            Credentials = config["ClientIntake:Smtp:Username"] is { Length: > 0 } username
                ? new NetworkCredential(username, config["ClientIntake:Smtp:Password"])
                : null,
        };
        using var message = new MailMessage(sender!, recipient!, subject, body);
        await client.SendMailAsync(message, ct);
    }

    private static Uri? PublicOrigin(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0 && uri.Scheme == Uri.UriSchemeHttps ? uri : null;

    public void Dispose() => client?.Dispose();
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
            WHERE "DevelopmentFixture" = {development} AND "NotifiedAt" IS NULL AND "NextNotificationAt" <= {now}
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
