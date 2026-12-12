using System.Net.Mail;
using Embm.EFiscal.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Tenants;

internal sealed class OfficialEmailSettings
{
    public bool DevelopmentFixture { get; set; }
    public string Email { get; set; } = "";
    public int Revision { get; set; }
}

internal sealed record OfficialEmailView(string? Email, int Revision, bool NotificationReady, bool Development);

internal static class OfficialEmail
{
    internal const string Manage = "Platform.ManageOfficialEmail";
    private sealed record Update(string? Email, int ExpectedRevision);

    internal static void Configure(ModelBuilder model)
    {
        var settings = model.Entity<OfficialEmailSettings>().ToTable("OfficialEmailSettings");
        settings.HasKey(x => x.DevelopmentFixture);
        settings.Property(x => x.DevelopmentFixture).ValueGeneratedNever();
        settings.Property(x => x.Email).HasMaxLength(254);
        settings.Property(x => x.Revision).IsConcurrencyToken();
    }

    internal static void Map(WebApplication app)
    {
        var settings = app.MapGroup("/api/vendor/official-email").WithTags("Official eFiscal email")
            .RequireAuthorization("vendor").AddEndpointFilter(ApiSupport.Protect);
        settings.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var db = http.RequestServices.GetRequiredService<EfiscalDbContext>();
            return await db.VendorConnectorGrants.AnyAsync(x => x.UserId == http.UserId() && x.Permission == Manage, http.RequestAborted)
                ? await next(context) : ApiSupport.Problem(403, "Official email management permission is required.");
        });
        settings.MapGet("/", async (ConnectionRequestNotifier notifier, CancellationToken ct) => Results.Ok(await notifier.Settings(ct)));
        settings.MapPut("/", Save);
        settings.MapPost("/test", Test).RequireRateLimiting("company-email-preview");
    }

    private static async Task<IResult> Save(Update input, HttpContext http, EfiscalDbContext db, IWebHostEnvironment env,
        ConnectionRequestNotifier notifier, CancellationToken ct)
    {
        var email = Address(input.Email);
        if (email is null) return ApiSupport.Invalid("email", "Enter a valid official email address.");
        var development = env.IsDevelopment();
        var row = await db.Set<OfficialEmailSettings>().FindAsync([development], ct);
        if (input.ExpectedRevision != (row?.Revision ?? 0)) return Stale();
        if (row is null)
        {
            row = new OfficialEmailSettings { DevelopmentFixture = development };
            db.Add(row);
        }
        if (!string.Equals(row.Email, email, StringComparison.Ordinal))
        {
            row.Email = email;
            row.Revision++;
            db.Audit("Platform.OfficialEmailUpdated", http.UserId());
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Stale(); }
            catch (DbUpdateException error) when (ApiSupport.IsUniqueViolation(error)) { return Stale(); }
        }
        return Results.Ok(await notifier.Settings(ct));
    }

    private static async Task<IResult> Test(HttpContext http, EfiscalDbContext db, ConnectionRequestNotifier notifier, CancellationToken ct)
    {
        var settings = await notifier.Settings(ct);
        if (!settings.NotificationReady) return ApiSupport.Problem(409, "The saved mailbox is not ready for notification delivery.");
        var reference = Guid.NewGuid();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try { await notifier.SendTest(settings.Email!, reference, timeout.Token); }
        catch (Exception error) when (!ct.IsCancellationRequested && error is SmtpException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return ApiSupport.Problem(503, "The test email could not be delivered to the configured mail service.");
        }
        db.Audit("Platform.OfficialEmailTestSent", http.UserId(), target: reference);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { reference });
    }

    internal static string? Address(string? value)
    {
        var trimmed = value?.Trim();
        return ApiSupport.Email(trimmed) && MailAddress.TryCreate(trimmed, out var address) && address.Address == trimmed ? trimmed : null;
    }

    private static IResult Stale() => ApiSupport.Problem(409, "Official email settings changed. Reload the page before saving.");
}
