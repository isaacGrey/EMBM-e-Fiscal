using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Tenants;

internal sealed class OnboardingMailJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubscriberId { get; set; }
    public Guid TargetId { get; set; }
    public bool DevelopmentFixture { get; set; }
    public string State { get; set; } = "Queued";
    public string? Payload { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

internal sealed class OnboardingMail(EfiscalDbContext db, IWebHostEnvironment environment,
    ConnectionRequestNotifier notifier, IDataProtectionProvider protection)
{
    private sealed record Message(string Recipient, string Subject, string Path, string Token, string? Body);
    private readonly IDataProtector protector = protection.CreateProtector("OnboardingMail.v1",
        environment.IsDevelopment() ? "Development" : "Production");

    internal bool Enabled => notifier.OnboardingSmtpEnabled;

    internal static void Configure(ModelBuilder model)
    {
        var jobs = model.Entity<OnboardingMailJob>().ToTable("OnboardingMailJobs");
        jobs.HasKey(x => x.Id);
        jobs.HasIndex(x => new { x.DevelopmentFixture, x.State, x.CreatedAt });
        jobs.HasIndex(x => new { x.SubscriberId, x.TargetId, x.CreatedAt });
        jobs.Property(x => x.State).HasMaxLength(24);
    }

    internal void Queue(Guid subscriber, Guid target, DateTimeOffset expiresAt, string recipient, string subject,
        string path, string token, string? body)
    {
        db.Add(new OnboardingMailJob
        {
            SubscriberId = subscriber, TargetId = target, ExpiresAt = expiresAt,
            DevelopmentFixture = environment.IsDevelopment(), CreatedAt = DateTimeOffset.UtcNow,
            Payload = protector.Protect(JsonSerializer.Serialize(new Message(recipient, subject, path, token, body)))
        });
    }

    internal Task<int> CancelQueued(Guid subscriber, Guid target, CancellationToken ct) =>
        db.Set<OnboardingMailJob>().Where(x => x.SubscriberId == subscriber && x.TargetId == target && x.State == "Queued")
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.State, "Superseded").SetProperty(x => x.Payload, (string?)null)
                .SetProperty(x => x.UpdatedAt, DateTimeOffset.UtcNow), ct);

    internal async Task<bool> ProcessNext(CancellationToken ct)
    {
        if (!Enabled) return false;
        var now = DateTimeOffset.UtcNow;
        var fixture = environment.IsDevelopment();
        await db.Set<OnboardingMailJob>().Where(x => x.DevelopmentFixture == fixture && x.State == "Sending" &&
                x.UpdatedAt < now.AddMinutes(-2))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.State, "OutcomeUnknown").SetProperty(x => x.UpdatedAt, now), ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var job = (await db.Set<OnboardingMailJob>().FromSql($"""
            SELECT * FROM "OnboardingMailJobs"
            WHERE "DevelopmentFixture" = {fixture} AND "State" = 'Queued'
            ORDER BY "CreatedAt", "Id" LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct)).SingleOrDefault();
        if (job is null) return false;
        var payload = job.Payload;
        job.Payload = null;
        job.UpdatedAt = now;
        job.State = job.ExpiresAt <= now ? "Expired" : "Sending";
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (job.State == "Expired" || payload is null) return true;

        try
        {
            var message = JsonSerializer.Deserialize<Message>(protector.Unprotect(payload))!;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            await notifier.SendOnboarding(message.Recipient, message.Subject, message.Path, message.Token, message.Body, timeout.Token);
            job.State = "AcceptedByRelay";
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            job.State = "DeliveryUnconfirmed";
        }
        job.UpdatedAt = DateTimeOffset.UtcNow;
        db.Audit("OnboardingEmail." + job.State, subscriber: job.SubscriberId, target: job.TargetId);
        await db.SaveChangesAsync(ct);
        return true;
    }
}

internal sealed class OnboardingMailWorker(IServiceScopeFactory scopes, ILogger<OnboardingMailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                for (var processed = 0; processed < 20; processed++)
                {
                    using var scope = scopes.CreateScope();
                    if (!await scope.ServiceProvider.GetRequiredService<OnboardingMail>().ProcessNext(stoppingToken)) break;
                }
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Onboarding email processing could not complete.");
            }
        }
    }
}
