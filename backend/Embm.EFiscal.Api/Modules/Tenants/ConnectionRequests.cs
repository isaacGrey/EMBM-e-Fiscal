using System.Net.Mail;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Billing;
using Embm.EFiscal.Api.Modules.CompanyConfiguration;
using Embm.EFiscal.Api.Modules.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Tenants;

internal sealed class ConnectionRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CompanyName { get; set; } = "";
    public string ContactName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Connection { get; set; } = "";
    public string? Notes { get; set; }
    public JsonElement? Profile { get; set; }
    public bool DevelopmentFixture { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset? ContactedAt { get; set; }
    public Guid? SubscriberId { get; set; }
    public DateTimeOffset? NotifiedAt { get; set; }
    public DateTimeOffset NextNotificationAt { get; set; }
    public string? EmailConfirmationHash { get; set; }
    public DateTimeOffset? EmailConfirmationExpiresAt { get; set; }
    public DateTimeOffset? EmailConfirmedAt { get; set; }
    public int EmailConfirmationFailures { get; set; }
}

internal static class ConnectionRequests
{
    internal const string Manual = "manual";
    internal const string AccountingSuite = "AccountingSuite / 1C";
    private static readonly string[] Connections = [AccountingSuite, "Other accounting software", "Standalone eFiscal"];
    private sealed record Intake(string? CompanyName, string? ContactName, string? Email, string? Phone,
        string? Connection, string? Notes, bool ContactConsent, SubmittedCompanyProfile? Profile);
    private sealed record SubmittedCompanyProfile(string? Address, string? Tin, string? VatStatus, string? RdoCode,
        string? RegistrationDetails, string? BusinessClassification, string? TradeName, string? Logo);
    private sealed record Approval(int UserLimit);
    private sealed record VendorRequestFields(string? CompanyName, string? ContactName, string? Email, string? Phone,
        string? Connection, string? Notes);
    private sealed record VendorIntake(Guid OperationId, string? CompanyName, string? ContactName, string? Email, string? Phone, int UserLimit);
    private sealed record Confirmation(Guid Request, string? Code);
    private static readonly PasswordHasher<ConnectionRequest> ConfirmationHasher = new();
    private static readonly TimeSpan ConfirmationDuration = TimeSpan.FromMinutes(30);
    private const int ConfirmationAttempts = 5;

    internal static void Configure(ModelBuilder model)
    {
        var request = model.Entity<ConnectionRequest>().ToTable("ConnectionRequests");
        request.Property(x => x.CompanyName).HasMaxLength(150);
        request.Property(x => x.ContactName).HasMaxLength(100);
        request.Property(x => x.Email).HasMaxLength(254);
        request.Property(x => x.Phone).HasMaxLength(30);
        request.Property(x => x.Connection).HasMaxLength(60);
        request.Property(x => x.Notes).HasMaxLength(1000);
        request.Property(x => x.Profile).HasColumnType("jsonb");
        request.Property(x => x.EmailConfirmationHash).HasMaxLength(128);
        request.HasIndex(x => x.CreatedAt);
        request.HasIndex(x => x.NextNotificationAt).HasFilter("\"NotifiedAt\" IS NULL");
        request.HasOne<Subscriber>().WithOne().HasForeignKey<ConnectionRequest>(x => x.SubscriberId).OnDelete(DeleteBehavior.Restrict);
    }

    internal static void Map(WebApplication app)
    {
        app.MapPost("/api/connection-requests", Submit).AllowAnonymous().AddEndpointFilter(ApiSupport.Protect)
            .RequireRateLimiting("connection-request");
        app.MapGet("/api/connection-requests/rdos", async (EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct) =>
            Results.Ok(await TenantEndpoints.OnboardingRdos(db, env.IsDevelopment(), ct))).AllowAnonymous();
        app.MapPost("/api/connection-requests/confirm-email", ConfirmEmail).AllowAnonymous().AddEndpointFilter(ApiSupport.Protect)
            .RequireRateLimiting("identity");
    }

    internal static void MapVendor(RouteGroupBuilder onboarding)
    {
        onboarding.MapGet("/requests", List);
        onboarding.MapPost("/requests", StartVendorOnboarding).RequireRateLimiting("identity");
        onboarding.MapPost("/requests/manual", (VendorRequestFields input, HttpContext http, EfiscalDbContext db,
            IWebHostEnvironment env, DevelopmentMailPolicy mail, CancellationToken ct) => SaveRequest(null, input, http, db, env, mail, ct));
        onboarding.MapPut("/requests/{id:guid}", (Guid id, VendorRequestFields input, HttpContext http, EfiscalDbContext db,
            IWebHostEnvironment env, DevelopmentMailPolicy mail, CancellationToken ct) => SaveRequest(id, input, http, db, env, mail, ct));
        onboarding.MapDelete("/requests/{id:guid}", (Guid id, HttpContext http, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct) =>
            SetArchived(id, true, http, db, env, ct));
        onboarding.MapPost("/requests/{id:guid}/restore", (Guid id, HttpContext http, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct) =>
            SetArchived(id, false, http, db, env, ct));
        onboarding.MapGet("/requests/{id:guid}/profile", Profile);
        onboarding.MapPut("/requests/{id:guid}/contacted", MarkContacted);
        onboarding.MapPost("/requests/{id:guid}/prepare", Prepare);
        onboarding.MapPost("/requests/{id:guid}/resend-confirmation", ResendConfirmation).RequireRateLimiting("identity");
    }

    private static async Task<IResult> SaveRequest(Guid? id, VendorRequestFields input, HttpContext http, EfiscalDbContext db,
        IWebHostEnvironment env, DevelopmentMailPolicy mail, CancellationToken ct)
    {
        var email = OfficialEmail.Address(input.Email);
        if (!ApiSupport.Text(input.CompanyName, 150) || !ApiSupport.Text(input.ContactName, 100) ||
            !ApiSupport.Text(input.Phone, 30) || !Connections.Contains(input.Connection) || !ApiSupport.Optional(input.Notes, 1000))
            return ApiSupport.Invalid("request", "Enter the company and contact details and select a connection type.");
        if (email is null || env.IsDevelopment() && !mail.AcceptsAddress(email))
            return ApiSupport.Invalid("email", "Enter an email address accepted by this environment.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var request = id is Guid current ? await Lock(current, env.IsDevelopment(), db, ct)
            : new ConnectionRequest { DevelopmentFixture = env.IsDevelopment(), CreatedAt = now, NextNotificationAt = now };
        if (request is null) return TenantAccess.Missing();
        if (request.SubscriberId.HasValue && !string.Equals(email, request.Email, StringComparison.OrdinalIgnoreCase))
            return ApiSupport.Problem(409, "The confirmed onboarding email cannot be changed here.");
        request.CompanyName = input.CompanyName!.Trim();
        request.ContactName = input.ContactName!.Trim();
        request.Email = request.SubscriberId.HasValue ? request.Email : email;
        request.Phone = input.Phone!.Trim();
        request.Connection = input.Connection!;
        request.Notes = input.Notes?.Trim();
        if (id is null) db.Add(request);
        db.Audit(id is null ? "ConnectionRequest.Created" : "ConnectionRequest.Updated", http.UserId(), request.SubscriberId, request.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return id is null ? Results.Created($"/api/vendor/onboarding/requests/{request.Id}", new { request.Id }) : Results.NoContent();
    }

    private static async Task<IResult> SetArchived(Guid id, bool archived, HttpContext http, EfiscalDbContext db,
        IWebHostEnvironment env, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var request = await Lock(id, env.IsDevelopment(), db, ct, includeArchived: true);
        if (request is null) return TenantAccess.Missing();
        if (request.ArchivedAt.HasValue != archived)
        {
            request.ArchivedAt = archived ? DateTimeOffset.UtcNow : null;
            db.Audit(archived ? "ConnectionRequest.Archived" : "ConnectionRequest.Restored", http.UserId(), request.SubscriberId, request.Id);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> StartVendorOnboarding(VendorIntake input, HttpContext http, EfiscalDbContext db,
        IWebHostEnvironment env, DevelopmentMailPolicy mail, IIdentityEmail delivery, OnboardingMail onboardingMail, CancellationToken ct)
    {
        if (input.OperationId == Guid.Empty || !ApiSupport.Text(input.CompanyName, 150) || !ApiSupport.Text(input.ContactName, 100) ||
            !ApiSupport.Text(input.Phone, 30) || input.UserLimit is < 1 or > 50)
            return ApiSupport.Invalid("companyName", "Enter the company and contact details, and choose 1 to 50 client users.");
        var email = OfficialEmail.Address(input.Email);
        if (email is null || env.IsDevelopment() && !mail.AcceptsAddress(email))
            return ApiSupport.Invalid("email", "Enter an email address accepted by this environment.");
        var request = await db.Set<ConnectionRequest>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.OperationId, ct);
        if (request is null)
        {
            var now = DateTimeOffset.UtcNow;
            request = new ConnectionRequest
            {
                Id = input.OperationId, CompanyName = input.CompanyName!.Trim(), ContactName = input.ContactName!.Trim(),
                Email = email, Phone = input.Phone!.Trim(), Connection = "Standalone eFiscal",
                DevelopmentFixture = env.IsDevelopment(), CreatedAt = now, ContactedAt = now, NotifiedAt = now, NextNotificationAt = now
            };
            db.Add(request);
            db.Audit("ConnectionRequest.CreatedByVendor", http.UserId(), target: request.Id);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException error) when (ApiSupport.IsUniqueViolation(error))
            { return ApiSupport.Problem(409, "This setup is already being saved. Retry the same operation."); }
        }
        else if (request.DevelopmentFixture != env.IsDevelopment() || request.Profile is not null ||
                 request.CompanyName != input.CompanyName!.Trim() || !string.Equals(request.Email, email, StringComparison.OrdinalIgnoreCase))
            return TenantAccess.Missing();
        return await Prepare(request.Id, new Approval(input.UserLimit), http, db, env, delivery, onboardingMail, ct);
    }

    private static async Task<IResult> Submit(Intake input, EfiscalDbContext db, IWebHostEnvironment env,
        DevelopmentMailPolicy mail, CancellationToken ct)
    {
        if (!ApiSupport.Text(input.CompanyName, 150)) return ApiSupport.Invalid("companyName", "Enter the company name.");
        if (!ApiSupport.Text(input.ContactName, 100)) return ApiSupport.Invalid("contactName", "Enter your name.");
        var email = input.Email?.Trim();
        if (!ApiSupport.Email(email) || !MailAddress.TryCreate(email, out var address) || address.Address != email)
            return ApiSupport.Invalid("email", "Enter a valid contact email address.");
        if (env.IsDevelopment() && !mail.AcceptsAddress(email))
            return ApiSupport.Invalid("email", "Use a synthetic contact email address ending in .test.");
        var phone = input.Phone?.Trim();
        if (phone is null || phone.Length > 30 || !phone.Any(char.IsAsciiDigit) ||
            phone.Any(c => !char.IsAsciiDigit(c) && c is not ('+' or '(' or ')' or ' ' or '-')))
            return ApiSupport.Invalid("phone", "Enter a valid contact number.");
        if (!Connections.Contains(input.Connection)) return ApiSupport.Invalid("connection", "Choose an available connection type.");
        if (!ApiSupport.Optional(input.Notes, 1000)) return ApiSupport.Invalid("notes", "Keep the notes within 1,000 characters.");
        if (!input.ContactConsent) return ApiSupport.Invalid("contactConsent", "Allow EMBM Services OPC to contact you about this request.");
        var profile = input.Profile;
        if (profile is null || !ApiSupport.Text(profile.Address, 300))
            return ApiSupport.Invalid("address", "Enter the full registered business address.");
        if (!TenantEndpoints.ValidTin(profile.Tin))
            return ApiSupport.Invalid("tin", "Enter a 9- or 12-digit TIN, with optional hyphens.");
        var rdo = profile.RdoCode?.Trim().ToUpperInvariant();
        if (rdo is not { Length: 3 or 4 } || !rdo[..3].All(char.IsAsciiDigit) ||
            (rdo.Length == 4 && !char.IsAsciiLetterUpper(rdo[3])) || profile.VatStatus is not ("VAT" or "NonVAT" or "Exempt"))
            return ApiSupport.Invalid("rdoCode", "Enter the registered RDO code and VAT status.");
        if (!ApiSupport.Text(profile.RegistrationDetails, 500) || !ApiSupport.Text(profile.BusinessClassification, 60) ||
            !ApiSupport.Optional(profile.TradeName, 150))
            return ApiSupport.Invalid("registrationDetails", "Enter the business classification and BIR registration details.");
        if (!TemplateRules.ValidLogo(profile.Logo))
            return ApiSupport.Invalid("logo", TemplateRules.LogoSizeMessage);
        var now = DateTimeOffset.UtcNow;
        var request = new ConnectionRequest
        {
            CompanyName = input.CompanyName!.Trim(), ContactName = input.ContactName!.Trim(), Email = email!,
            Phone = phone, Connection = input.Connection!, Notes = input.Notes?.Trim(),
            Profile = Modules.Documents.DocumentRules.Freeze(profile with
            {
                Address = profile.Address!.Trim(), Tin = profile.Tin!.Trim(), RdoCode = rdo,
                RegistrationDetails = profile.RegistrationDetails!.Trim(), BusinessClassification = profile.BusinessClassification!.Trim(),
                TradeName = profile.TradeName?.Trim()
            }),
            DevelopmentFixture = env.IsDevelopment(), CreatedAt = now, NextNotificationAt = now,
        };
        db.Set<ConnectionRequest>().Add(request);
        await db.SaveChangesAsync(ct);
        return Results.Accepted(value: new { reference = request.Id });
    }

    private static async Task<IResult> List(int? page, string? status, bool? deleted, EfiscalDbContext db, IWebHostEnvironment env,
        ConnectionRequestNotifier notifier, CancellationToken ct)
    {
        const int size = 20;
        var number = Math.Clamp(page ?? 1, 1, 10000);
        var development = env.IsDevelopment();
        var requests = db.Set<ConnectionRequest>().AsNoTracking().Where(x =>
            x.DevelopmentFixture == development && (x.ArchivedAt != null) == (deleted == true));
        requests = status switch
        {
            "new" => requests.Where(x => x.ContactedAt == null),
            "contacted" => requests.Where(x => x.ContactedAt != null && x.SubscriberId == null),
            "approved" => requests.Where(x => x.SubscriberId != null),
            _ => requests,
        };
        var total = await requests.CountAsync(ct);
        var items = await requests.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((number - 1) * size).Take(size)
            .Select(x => new { x.Id, x.CompanyName, x.ContactName, x.Email, x.Phone, x.Connection, x.Notes, x.CreatedAt,
                x.ContactedAt, x.SubscriberId, x.NotifiedAt, x.EmailConfirmedAt, x.ArchivedAt, hasProfile = x.Profile != null,
                company = db.Companies.Where(c => c.SubscriberId == x.SubscriberId).Select(c => new { c.Id, c.RegisteredName }).FirstOrDefault() })
            .ToArrayAsync(ct);
        var mailbox = await notifier.Settings(ct);
        return Results.Ok(new { items, total, page = number, pageSize = size, mailbox = mailbox.Email, mailbox.NotificationReady });
    }

    private static async Task<IResult> Profile(Guid id, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        var development = env.IsDevelopment();
        var request = await db.Set<ConnectionRequest>().AsNoTracking()
            .Where(x => x.Id == id && x.DevelopmentFixture == development)
            .Select(x => new { x.Profile }).SingleOrDefaultAsync(ct);
        return request?.Profile is { } profile ? Results.Ok(profile) : TenantAccess.Missing();
    }

    private static async Task<IResult> MarkContacted(Guid id, HttpContext http, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var request = await Lock(id, env.IsDevelopment(), db, ct);
        if (request is null) return TenantAccess.Missing();
        if (request.ContactedAt is not null) return Results.NoContent();
        request.ContactedAt = DateTimeOffset.UtcNow;
        db.Audit("ConnectionRequest.Contacted", http.UserId(), target: id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Prepare(Guid id, Approval input, HttpContext http, EfiscalDbContext db,
        IWebHostEnvironment env, IIdentityEmail delivery, OnboardingMail onboardingMail, CancellationToken ct)
    {
        if (input.UserLimit is < 1 or > 50) return ApiSupport.Invalid("userLimit", "Choose 1 to 50 client users.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var request = await Lock(id, env.IsDevelopment(), db, ct);
        if (request is null) return TenantAccess.Missing();
        if (request.SubscriberId is Guid existing) return Results.Ok(new { subscriberId = existing });
        if (request.ContactedAt is null) return ApiSupport.Problem(409, "Contact the client before approving company setup.");
        if (!delivery.Available && !onboardingMail.Enabled) return ApiSupport.Problem(503, "Onboarding email delivery is unavailable.");
        var now = DateTimeOffset.UtcNow;
        var subscriber = new Subscriber
        {
            Name = request.CompanyName, Status = CommercialStatus.Active, PlanId = Manual, Billing = Manual,
            CompanyLimit = 1, UserLimit = input.UserLimit, DevelopmentFixture = request.DevelopmentFixture, CreatedAt = now,
        };
        request.SubscriberId = subscriber.Id;
        var code = NewConfirmation(request, now);
        if (onboardingMail.Enabled) QueueConfirmation(request, code, onboardingMail);
        db.AddRange(subscriber, new CreditWallet { SubscriberId = subscriber.Id, CreatedAt = now });
        db.Audit("ConnectionRequest.Approved", http.UserId(), subscriber.Id, request.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (!onboardingMail.Enabled) await SendConfirmation(request, code, delivery, ct);
        return Results.Ok(new { subscriberId = subscriber.Id });
    }

    private static string NewConfirmation(ConnectionRequest request, DateTimeOffset now)
    {
        var code = RandomNumberGenerator.GetInt32(100_000_000).ToString("D8", CultureInfo.InvariantCulture);
        request.EmailConfirmationHash = ConfirmationHasher.HashPassword(request, code);
        request.EmailConfirmationExpiresAt = now + ConfirmationDuration;
        request.EmailConfirmationFailures = 0;
        return code;
    }

    private const string ConfirmationSubject = "Confirm your eFiscal onboarding";
    private const string ConfirmationPath = "/onboarding/confirm";
    private static string ConfirmationBody(string code) =>
        $"EMBM Services OPC approved your onboarding application. Open the confirmation link and enter this one-time email code: {code}. It expires in 30 minutes.";

    private static Task SendConfirmation(ConnectionRequest request, string code, IIdentityEmail delivery, CancellationToken ct) =>
        delivery.SendAsync(request.Email, ConfirmationSubject, ConfirmationPath, request.Id.ToString("D"), ct, ConfirmationBody(code));

    private static void QueueConfirmation(ConnectionRequest request, string code, OnboardingMail mail) =>
        mail.Queue(request.SubscriberId!.Value, request.Id, request.EmailConfirmationExpiresAt!.Value, request.Email,
            ConfirmationSubject, ConfirmationPath, request.Id.ToString("D"), ConfirmationBody(code));

    private static async Task<IResult> ResendConfirmation(Guid id, HttpContext http, EfiscalDbContext db,
        IWebHostEnvironment env, IIdentityEmail delivery, OnboardingMail onboardingMail, CancellationToken ct)
    {
        if (!delivery.Available && !onboardingMail.Enabled) return ApiSupport.Problem(503, "Onboarding email delivery is unavailable.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var request = await Lock(id, env.IsDevelopment(), db, ct);
        if (request?.SubscriberId is not Guid subscriber) return TenantAccess.Missing();
        if (request.EmailConfirmedAt is not null) return Results.NoContent();
        var now = DateTimeOffset.UtcNow;
        if (request.EmailConfirmationExpiresAt is { } expires && now < expires - ConfirmationDuration + TimeSpan.FromMinutes(1))
            return ApiSupport.Problem(409, "Wait one minute before sending another confirmation code.");
        var code = NewConfirmation(request, now);
        if (onboardingMail.Enabled)
        {
            await onboardingMail.CancelQueued(subscriber, request.Id, ct);
            QueueConfirmation(request, code, onboardingMail);
        }
        db.Audit("ConnectionRequest.EmailConfirmationResent", http.UserId(), subscriber, request.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (!onboardingMail.Enabled) await SendConfirmation(request, code, delivery, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ConfirmEmail(Confirmation input, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        static IResult Invalid() => ApiSupport.Invalid("code", "The confirmation code is invalid, expired, or unavailable.");
        if (input.Code is not { Length: 8 } code || !code.All(char.IsAsciiDigit)) return Invalid();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var request = await Lock(input.Request, env.IsDevelopment(), db, ct);
        var now = DateTimeOffset.UtcNow;
        if (request?.SubscriberId is not Guid subscriber || request.EmailConfirmedAt is not null ||
            request.EmailConfirmationHash is not { } hash || request.EmailConfirmationExpiresAt is not { } expiry ||
            expiry <= now || request.EmailConfirmationFailures >= ConfirmationAttempts) return Invalid();
        if (ConfirmationHasher.VerifyHashedPassword(request, hash, code) == PasswordVerificationResult.Failed)
        {
            request.EmailConfirmationFailures++;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Invalid();
        }
        request.EmailConfirmedAt = now;
        request.EmailConfirmationHash = null;
        request.EmailConfirmationExpiresAt = null;
        db.Audit("ConnectionRequest.EmailConfirmed", null, subscriber, request.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    internal static async Task<IResult> Setup(Guid id, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        var development = env.IsDevelopment();
        var request = await db.Set<ConnectionRequest>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.DevelopmentFixture == development && x.SubscriberId != null && x.ArchivedAt == null, ct);
        if (request?.SubscriberId is not Guid subscriberId) return TenantAccess.Missing();
        var subscriber = await db.Subscribers.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == subscriberId && x.Status == CommercialStatus.Active && x.Billing == Manual && x.DevelopmentFixture == development, ct);
        if (subscriber is null) return TenantAccess.Missing();
        var companies = await db.Companies.Where(c => c.SubscriberId == subscriber.Id)
            .Select(c => new { c.Id, c.Code, c.RegisteredName,
                databaseProvisioned = db.Set<CompanyDatabaseBinding>().Any(binding => binding.SubscriberId == c.SubscriberId && binding.CompanyId == c.Id)
            }).ToArrayAsync(ct);
        var ownerAssigned = await db.SubscriberMemberships.AnyAsync(x => x.SubscriberId == subscriber.Id && x.RoleId == Permissions.Owner, ct);
        var emailDelivery = await db.Set<OnboardingMailJob>().Where(x => x.SubscriberId == subscriber.Id && x.TargetId == id)
            .OrderByDescending(x => x.CreatedAt).Select(x => x.State).FirstOrDefaultAsync(ct);
        return Results.Ok(new { subscriber.Id, subscriber.Name, request.Email, request.Phone, request.Profile, request.EmailConfirmedAt, companies, ownerAssigned,
            emailDelivery, rdos = await TenantEndpoints.OnboardingRdos(db, development, ct) });
    }

    private static async Task<ConnectionRequest?> Lock(Guid id, bool development, EfiscalDbContext db, CancellationToken ct, bool includeArchived = false) =>
        (await db.Set<ConnectionRequest>().FromSql($"""
            SELECT * FROM "ConnectionRequests" WHERE "Id" = {id} AND "DevelopmentFixture" = {development}
                AND ({includeArchived} OR "ArchivedAt" IS NULL) FOR UPDATE
            """).ToListAsync(ct)).SingleOrDefault();
}
