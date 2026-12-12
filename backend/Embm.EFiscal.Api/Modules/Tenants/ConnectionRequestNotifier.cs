using System.Net;
using System.Net.Mail;
using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Tenants;

internal sealed class ConnectionRequestNotifier(IConfiguration config, IWebHostEnvironment env) : IDisposable
{
    private readonly string? developmentMailbox = config["ClientIntake:DevelopmentMailbox"];
    private readonly string? recipient = Address(config["ClientIntake:Mailbox"]);
    private readonly string? sender = Address(config["ClientIntake:Smtp:Sender"]);
    private readonly string? host = config["ClientIntake:Smtp:Host"];
    private readonly int port = config.GetValue("ClientIntake:Smtp:Port", 587);
    private readonly Uri? origin = PublicOrigin(config["ClientIntake:PublicOrigin"], env.IsDevelopment());
    private SmtpClient? client;

    internal string? Mailbox => origin is not null && (env.IsDevelopment()
        ? !string.IsNullOrWhiteSpace(developmentMailbox) && recipient?.EndsWith(".test", StringComparison.OrdinalIgnoreCase) == true
        : sender is not null && !string.IsNullOrWhiteSpace(host) && port is > 0 and <= 65535) ? recipient : null;

    internal async Task Send(Guid request, CancellationToken ct)
    {
        var url = new Uri(origin!, "/portal/vendor/connection-requests");
        const string subject = "New EMBM eFiscal connection request";
        var body = $"Request reference: {request:D}\nReview and reply from the vendor portal: {url}";
        if (env.IsDevelopment())
        {
            Directory.CreateDirectory(developmentMailbox!);
            var path = Path.Combine(developmentMailbox!, $"connection-request-{request:N}.json");
            await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(new { recipient, subject, body, url = url.AbsoluteUri }), ct);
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

    private static string? Address(string? value) =>
        MailAddress.TryCreate(value, out var address) && address.Address == value ? value : null;

    private static Uri? PublicOrigin(string? value, bool development) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0 && (development
            ? uri.IsLoopback && uri.Scheme is "http" or "https"
            : uri.Scheme == Uri.UriSchemeHttps) ? uri : null;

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
        if (notifier.Mailbox is null) return false;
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
            await notifier.Send(request.Id, timeout.Token);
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
