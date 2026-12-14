using System.Net.Mail;
using Embm.EFiscal.Api.Infrastructure;
using MailKit.Net.Smtp;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Tenants;

internal sealed class OfficialEmailSettings
{
    public bool DevelopmentFixture { get; set; }
    public string Email { get; set; } = "";
    public string? SmtpProfile { get; set; }
    public int Revision { get; set; }
}

internal sealed record OfficialEmailView(string? Email, int Revision, bool NotificationReady, bool Development,
    string? SmtpHost, int SmtpPort, string? SmtpSender, string? SmtpUsername, bool SmtpPasswordConfigured,
    bool TestReady, string TestDelivery, OfficialRelay[] ApprovedRelays);
internal sealed record OfficialRelay(string Host, int Port, string Sender);
internal sealed record OfficialSmtpProfile(string? Username, string? Password);
internal sealed record ProtectedOfficialRelay(string Host, int Port, string Sender, OfficialSmtpProfile Profile);

internal static class OfficialEmail
{
    internal const string Manage = "Platform.ManageOfficialEmail";
    private sealed record Update(string? Email, int ExpectedRevision, string? SmtpUsername, string? SmtpPassword,
        bool ClearSmtpPassword = false, string? SmtpHost = null, int? SmtpPort = null, string? SmtpSender = null);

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
        var hasSmtpUpdate = input.SmtpUsername is not null || input.SmtpPassword is not null || input.ClearSmtpPassword ||
            input.SmtpHost is not null || input.SmtpPort is not null || input.SmtpSender is not null;
        if (hasSmtpUpdate && (input.SmtpUsername?.Length > 254 ||
            input.SmtpPassword?.Length > 1024 ||
            (input.ClearSmtpPassword && input.SmtpPassword is not null)))
            return ApiSupport.Invalid("smtpUsername", "Check the SMTP credentials and password options.");
        if (hasSmtpUpdate)
        {
            var current = notifier.Profile(row.SmtpProfile);
            var relay = notifier.FindRelay(input.SmtpHost?.Trim() ?? current?.Host,
                input.SmtpPort ?? current?.Port, input.SmtpSender?.Trim() ?? current?.Sender);
            if (relay is null)
                return ApiSupport.Invalid("smtpHost", "Choose an approved combination of SMTP host, port, and sender.");
            var username = input.SmtpUsername?.Trim() ?? current?.Profile.Username;
            var sameAccount = current is not null &&
                notifier.FindRelay(current.Host, current.Port, current.Sender) == relay &&
                string.Equals(username, current.Profile.Username, StringComparison.Ordinal);
            var password = input.ClearSmtpPassword ? null : input.SmtpPassword ?? (sameAccount ? current!.Profile.Password : null);
            if (!string.IsNullOrEmpty(password) && string.IsNullOrEmpty(username))
                return ApiSupport.Invalid("smtpUsername", "Enter the SMTP username for this password.");
            row.SmtpProfile = notifier.ProtectProfile(new(relay.Host, relay.Port, relay.Sender, new(string.IsNullOrEmpty(username) ? null : username, password)));
        }
        if (hasSmtpUpdate || !string.Equals(row.Email, email, StringComparison.Ordinal))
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
        if (!settings.TestReady) return ApiSupport.Problem(409, "Check the saved official address and SMTP settings before sending a test.");
        var reference = Guid.NewGuid();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try { await notifier.SendTest(settings.Email!, reference, timeout.Token); }
        catch (Exception error) when (!ct.IsCancellationRequested && error is SmtpCommandException or SmtpProtocolException or
            MailKit.Security.AuthenticationException or MailKit.Security.SslHandshakeException or System.Net.Sockets.SocketException or
            IOException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException or NotSupportedException)
        {
            db.Audit("Platform.OfficialEmailTestFailed", http.UserId(), target: reference);
            await db.SaveChangesAsync(ct);
            return ApiSupport.Problem(503, "The test email could not be delivered to the configured mail service.");
        }
        db.Audit("Platform.OfficialEmailTestSent", http.UserId(), target: reference);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { reference, delivery = settings.TestDelivery });
    }

    internal static string? Address(string? value)
    {
        var trimmed = value?.Trim();
        return ApiSupport.Email(trimmed) && MailAddress.TryCreate(trimmed, out var address) && address.Address == trimmed ? trimmed : null;
    }

    private static IResult Stale() => ApiSupport.Problem(409, "Official email settings changed. Reload the page before saving.");
}
