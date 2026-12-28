using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Identity;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.CompanyConfiguration;

public sealed record SelectTemplateDefault(Guid? TemplateId);

public static class CompanyConfigurationEndpoints
{
    public static void MapCompanyConfiguration(this WebApplication app)
    {
        var group = app.MapGroup("/api/workspace/{subscriberId:guid}/companies/{companyId:guid}/configuration")
            .WithTags("Company delivery configuration").RequireAuthorization("customer");
        group.AddEndpointFilter(ApiSupport.Protect);
        group.AddEndpointFilter(RequireCompany);
        group.MapGet("/sender", GetSender);
        group.MapPut("/sender", SaveSender).AddEndpointFilter(Transaction).WithMetadata(new CompanyActivity.DetailedMutation());
        group.MapPost("/sender/validate", (SenderProfile input) => TemplateRules.ValidateSender(input) ??
            Results.Ok(new { state = "ConfigurationValid", connectivityChecked = false, senderVerified = false }));
        group.MapPost("/sender/smtp/{operation}", VerifySmtp).RequireRateLimiting("company-email-preview");
        if (app.Environment.IsDevelopment())
            group.MapPost("/sender/test", TestSender).RequireRateLimiting("company-email-preview");
        group.MapGet("/templates/{kind}/{documentType}", ListTemplates);
        group.MapPost("/templates/{kind}/{documentType}", CreateTemplate).AddEndpointFilter(Transaction).WithMetadata(new CompanyActivity.DetailedMutation());
        group.MapPut("/templates/{kind}/{documentType}/default", SetDefault).AddEndpointFilter(Transaction).WithMetadata(new CompanyActivity.DetailedMutation());
        group.MapGet("/templates/{templateId:guid}", GetTemplate);
        group.MapPut("/templates/{templateId:guid}", UpdateTemplate).AddEndpointFilter(Transaction).WithMetadata(new CompanyActivity.DetailedMutation());
        group.MapPost("/templates/{templateId:guid}/duplicate", Duplicate).AddEndpointFilter(Transaction).WithMetadata(new CompanyActivity.DetailedMutation());
        group.MapPost("/templates/{templateId:guid}/restore", Restore).AddEndpointFilter(Transaction).WithMetadata(new CompanyActivity.DetailedMutation());
        group.MapPost("/email-preview/{documentType}", PreviewEmail).RequireRateLimiting("company-email-preview");
        group.MapPost("/email-preview/{documentType}/test", TestEmail).RequireRateLimiting("company-email-preview");
    }

    private static (Guid Subscriber, Guid Company) Scope(HttpContext http) =>
        (Guid.Parse((string)http.Request.RouteValues["subscriberId"]!), Guid.Parse((string)http.Request.RouteValues["companyId"]!));

    private static async ValueTask<object?> RequireCompany(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var db = http.RequestServices.GetRequiredService<EfiscalDbContext>();
        var scope = Scope(http);
        if (await TenantAccess.CompanyAsync(db, http, scope.Subscriber, scope.Company, Permissions.CompanyManage, http.RequestAborted) is null)
            return TenantAccess.Missing();
        return await next(context);
    }

    private static async ValueTask<object?> Transaction(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var db = http.RequestServices.GetRequiredService<EfiscalDbContext>();
        var (subscriber, company) = Scope(http);
        var ct = http.RequestAborted;
        await using var transaction = await db.LockSubscriberAsync(subscriber, ct);
        if (await TenantAccess.CompanyAsync(db, http, subscriber, company, Permissions.CompanyManage, ct) is null)
            return TenantAccess.Missing();
        var result = await next(context);
        if (result is not IStatusCodeHttpResult { StatusCode: >= 400 }) await transaction.CommitAsync(ct);
        return result;
    }

    private static async Task<IResult> GetSender(Guid subscriberId, Guid companyId, EfiscalDbContext db, ICompanyMailSampleSink sink,
        DevelopmentMailPolicy mail, CompanySmtp smtp, CancellationToken ct)
    {
        var row = await db.CompanyEmailSettings.FindAsync([subscriberId, companyId], ct);
        var profile = row is null ? null : JsonSerializer.Deserialize<SenderProfile>(row.ProfileJson, TemplateRules.Json);
        var credential = row is null ? null : await smtp.Find(subscriberId, companyId, row.Revision, ct);
        var smtpApproved = profile is not null && smtp.Approved(companyId, profile);
        var canTestLocally = await LocalSampleAllowed(subscriberId, db, sink, ct);
        var sampleHistory = await db.SecurityAudits.AsNoTracking()
            .Where(x => x.SubscriberId == subscriberId && x.TargetId == companyId &&
                (x.Action == "CompanyEmailSampleWritten" || x.Action == "CompanyEmailSampleFailed" ||
                 x.Action == "CompanySmtp.TestAccepted" || x.Action == "CompanySmtp.TestUnconfirmed"))
            .OrderByDescending(x => x.Id).Take(15)
            .Select(x => new { x.At, status = x.Action == "CompanyEmailSampleWritten" ? "Local preview written" :
                x.Action == "CompanySmtp.TestAccepted" ? "Accepted by SMTP relay" :
                x.Action == "CompanySmtp.TestUnconfirmed" ? "SMTP test unconfirmed" : "Local preview failed" }).ToListAsync(ct);
        var lastSuccessfulTestAt = await db.SecurityAudits.AsNoTracking()
            .Where(x => x.SubscriberId == subscriberId && x.TargetId == companyId && x.Action == "CompanyEmailSampleWritten")
            .OrderByDescending(x => x.Id).Select(x => (DateTimeOffset?)x.At).FirstOrDefaultAsync(ct);
        return Results.Ok(new
        {
            profile,
            revision = row?.Revision ?? 0, updatedAt = row?.UpdatedAt, testMailboxAvailable = canTestLocally,
            localSenderReady = canTestLocally && profile is { Provider: "platform" } && mail.AcceptsAddress(profile.SenderEmail),
            smtpApproved, smtpRelays = smtp.Relays(companyId), smtpUsername = credential is null ? null : smtp.Read(credential).Username,
            smtpPasswordConfigured = credential is not null,
            senderVerified = smtpApproved && credential?.VerifiedAt != null, state = "PendingProviderAuthorization",
            connectionStatus = smtpApproved && credential?.VerifiedAt != null ? "SmtpVerified" : "PendingProviderAuthorization",
            sampleHistory, lastSuccessfulTestAt
        });
    }

    private static async Task<bool> LocalSampleAllowed(Guid subscriber, EfiscalDbContext db, ICompanyMailSampleSink sink, CancellationToken ct) =>
        sink.Available && await db.Subscribers.AnyAsync(x => x.Id == subscriber && x.DevelopmentFixture, ct);

    private static async Task<IResult> SaveSender(Guid subscriberId, Guid companyId, SenderUpdate input, HttpContext http,
        EfiscalDbContext db, CompanySmtp smtp, CancellationToken ct)
    {
        if (TemplateRules.ValidateSender(input.Profile) is { } problem) return problem;
        var row = await db.CompanyEmailSettings.FindAsync([subscriberId, companyId], ct);
        if ((row?.Revision ?? 0) != input.ExpectedRevision) return Conflict();
        var previous = row is null ? null : JsonSerializer.Deserialize<SenderProfile>(row.ProfileJson, TemplateRules.Json);
        var credential = row is null ? null : await smtp.Find(subscriberId, companyId, row.Revision, ct);
        SmtpCredentials? next = null;
        DateTimeOffset? verified = null;
        if (input.SmtpUsername is not null || input.SmtpPassword is not null)
        {
            if (!smtp.Approved(companyId, input.Profile))
                return ApiSupport.Invalid("smtpHost", "Choose a password-based SMTP relay approved for this company and sender.");
            if (!ApiSupport.Text(input.SmtpUsername, 254) || input.SmtpUsername!.Any(char.IsControl) ||
                input.SmtpPassword is not { Length: > 0 and <= 1024 })
                return ApiSupport.Invalid("smtpPassword", "Enter an SMTP username and password.");
            next = new(input.SmtpUsername!.Trim(), input.SmtpPassword);
        }
        else if (credential is not null && previous is not null && smtp.Approved(companyId, input.Profile) &&
            previous.SenderEmail == input.Profile.SenderEmail && previous.SmtpHost == input.Profile.SmtpHost &&
            previous.SmtpPort == input.Profile.SmtpPort && previous.TlsMode == input.Profile.TlsMode &&
            previous.Authentication == input.Profile.Authentication)
        {
            next = smtp.Read(credential);
            verified = credential.VerifiedAt;
        }
        if (row is null)
        {
            row = new CompanyEmailSettings { SubscriberId = subscriberId, CompanyId = companyId };
            db.CompanyEmailSettings.Add(row);
        }
        var updated = input.Profile with
        {
            SenderName = input.Profile.SenderName.Trim(),
            ReplyTo = string.IsNullOrWhiteSpace(input.Profile.ReplyTo) ? null : input.Profile.ReplyTo
        };
        row.ProfileJson = JsonSerializer.Serialize(updated, TemplateRules.Json);
        row.UpdatedAt = DateTimeOffset.UtcNow;
        row.Revision++;
        if (next is not null) smtp.Save(subscriberId, companyId, row.Revision, next, verified);
        db.AuditSettings("CompanyEmailSettingsSaved", http.UserId(), subscriberId, companyId, companyId, null,
            ("Sender name", previous?.SenderName, updated.SenderName),
            ("Sender email", previous?.SenderEmail, updated.SenderEmail),
            ("Reply-to email", previous?.ReplyTo, updated.ReplyTo),
            ("Delivery provider", previous?.Provider, updated.Provider),
            ("SMTP host", previous?.SmtpHost, updated.SmtpHost),
            ("SMTP port", previous?.SmtpPort?.ToString(), updated.SmtpPort?.ToString()),
            ("TLS mode", previous?.TlsMode, updated.TlsMode),
            ("Authentication method", previous?.Authentication, updated.Authentication),
            ("SMTP credentials", credential is null ? "Not configured" : "Configured",
                next is null ? "Not configured" : credential is not null && input.SmtpPassword is not null ? "Replaced" : "Configured"));
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { row.Revision, row.UpdatedAt, state = "PendingProviderAuthorization" });
    }

    private static async Task<IResult> VerifySmtp(Guid subscriberId, Guid companyId, string operation, HttpContext http,
        EfiscalDbContext db, CompanySmtp smtp, CancellationToken ct)
    {
        if (operation is not ("connect" or "send")) return TenantAccess.Missing();
        var row = await db.CompanyEmailSettings.AsNoTracking().SingleOrDefaultAsync(x => x.SubscriberId == subscriberId && x.CompanyId == companyId, ct);
        var profile = row is null ? null : JsonSerializer.Deserialize<SenderProfile>(row.ProfileJson, TemplateRules.Json);
        var credential = row is null ? null : await smtp.Find(subscriberId, companyId, row.Revision, ct);
        if (profile is null || credential is null || !smtp.Approved(companyId, profile))
            return ApiSupport.Problem(409, "Save credentials for this company's approved SMTP relay first.");
        using var message = operation == "send" ? new MimeKit.MimeMessage() : null;
        if (message is not null)
        {
            message.From.Add(new MimeKit.MailboxAddress(profile.SenderName, profile.SenderEmail));
            message.To.Add(MimeKit.MailboxAddress.Parse(profile.SenderEmail));
            message.Subject = "EMBM eFiscal company email test";
            message.Body = new MimeKit.TextPart("plain") { Text = "This is a test from your company workspace." };
        }
        try { await smtp.Submit(companyId, profile, smtp.Read(credential), message, ct); }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            db.Audit("CompanySmtp.TestUnconfirmed", http.UserId(), subscriberId, companyId, companyId);
            await db.SaveChangesAsync(ct);
            return ApiSupport.Problem(503, "The SMTP test could not be confirmed. Check the saved settings.");
        }
        if (message is null) return Results.Ok(new { state = "Authenticated" });
        credential.VerifiedAt = DateTimeOffset.UtcNow;
        db.Audit("CompanySmtp.TestAccepted", http.UserId(), subscriberId, companyId, companyId);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { state = "AcceptedByRelay" });
    }

    private static async Task<IResult> ListTemplates(Guid subscriberId, Guid companyId, string kind, string documentType, EfiscalDbContext db, CancellationToken ct)
    {
        if (!TemplateRules.ValidType(kind, documentType)) return TenantAccess.Missing();
        var records = kind == "pdf" ? [] : await InScope(db, subscriberId, companyId).Where(x => x.Kind == kind && x.DocumentType == documentType)
            .OrderByDescending(x => x.IsDefault).ThenBy(x => x.Name).ToListAsync(ct);
        var defaults = TemplateRules.Defaults(documentType);
        var platform = kind == "pdf" && documentType == "invoice" ? await Modules.MasterData.FiscalDefaults.Current(db, ct) : null;
        var layout = platform is null ? defaults.Layout : Modules.MasterData.FiscalDefaults.Style(platform).Layout(platform.InvoicePaper);
        return Results.Ok(new { templates = records.Select(Info), defaultContent = kind == "email" ? (object)defaults.Email : layout,
            variables = TemplateRules.Fields });
    }

    private static async Task<IResult> CreateTemplate(Guid subscriberId, Guid companyId, string kind, string documentType, TemplateInput input,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (!TemplateRules.ValidType(kind, documentType)) return TenantAccess.Missing();
        if (kind == "pdf") return FixedLayout();
        if (Serialize(kind, input) is not { } content) return InvalidTemplate();
        return await AddTemplate(subscriberId, companyId, kind, documentType, input.Name.Trim(), content, http, db, ct);
    }

    private static async Task<IResult> AddTemplate(Guid subscriberId, Guid companyId, string kind, string documentType, string name, string content,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (await InScope(db, subscriberId, companyId).CountAsync(x => x.Kind == kind && x.DocumentType == documentType, ct) >= 20)
            return ApiSupport.Problem(409, "Template limit reached for this document type");
        var template = new CompanyTemplate { SubscriberId = subscriberId, CompanyId = companyId, Kind = kind, DocumentType = documentType };
        db.CompanyTemplates.Add(template);
        await AddVersion(template, name, content, "CompanyTemplateCreated", http, db, ct);
        return Results.Created($"{http.Request.PathBase}/api/workspace/{subscriberId}/companies/{companyId}/configuration/templates/{template.Id}", Info(template));
    }

    private static async Task<IResult> GetTemplate(Guid subscriberId, Guid companyId, Guid templateId, EfiscalDbContext db, CancellationToken ct)
    {
        var template = await InScope(db, subscriberId, companyId).SingleOrDefaultAsync(x => x.Id == templateId, ct);
        if (template is null) return TenantAccess.Missing();
        var versions = Versions(db, template);
        var current = await versions.SingleAsync(x => x.Version == template.CurrentVersion, ct);
        var history = await versions.OrderByDescending(x => x.Version)
            .Select(x => new { x.Version, x.Name, x.CreatedAt }).ToListAsync(ct);
        using var content = JsonDocument.Parse(current.ContentJson);
        return Results.Ok(new { template = Info(template), content = content.RootElement.Clone(), history });
    }

    private static async Task<IResult> UpdateTemplate(Guid subscriberId, Guid companyId, Guid templateId, TemplateInput input,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        var template = await InScope(db, subscriberId, companyId).SingleOrDefaultAsync(x => x.Id == templateId, ct);
        if (template is null) return TenantAccess.Missing();
        if (template.Kind == "pdf") return FixedLayout();
        if (template.CurrentVersion != input.ExpectedVersion) return Conflict();
        if (Serialize(template.Kind, input) is not { } content) return InvalidTemplate();
        await AddVersion(template, input.Name.Trim(), content, "CompanyTemplateVersionSaved", http, db, ct);
        return Results.Ok(Info(template));
    }

    private static async Task<IResult> Restore(Guid subscriberId, Guid companyId, Guid templateId, ChangeVersion input,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        var template = await InScope(db, subscriberId, companyId).SingleOrDefaultAsync(x => x.Id == templateId, ct);
        if (template is null) return TenantAccess.Missing();
        if (template.Kind == "pdf") return FixedLayout();
        if (template.CurrentVersion != input.ExpectedVersion) return Conflict();
        var previous = await Versions(db, template).SingleOrDefaultAsync(x => x.Version == input.Version, ct);
        if (previous is null) return TenantAccess.Missing();
        await AddVersion(template, previous.Name, previous.ContentJson, "CompanyTemplateVersionRestored", http, db, ct);
        return Results.Ok(Info(template));
    }

    private static async Task<IResult> Duplicate(Guid subscriberId, Guid companyId, Guid templateId, DuplicateTemplate input,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        var template = await InScope(db, subscriberId, companyId).SingleOrDefaultAsync(x => x.Id == templateId, ct);
        if (template is null) return TenantAccess.Missing();
        if (template.Kind == "pdf") return FixedLayout();
        if (!ApiSupport.Text(input.Name, 100) || input.Name.Any(char.IsControl)) return InvalidTemplate();
        var latest = await Versions(db, template).SingleAsync(x => x.Version == template.CurrentVersion, ct);
        return await AddTemplate(subscriberId, companyId, template.Kind, template.DocumentType, input.Name.Trim(), latest.ContentJson, http, db, ct);
    }

    private static async Task<IResult> SetDefault(Guid subscriberId, Guid companyId, string kind, string documentType, SelectTemplateDefault input,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (!TemplateRules.ValidType(kind, documentType)) return TenantAccess.Missing();
        if (kind == "pdf") return FixedLayout();
        var matching = InScope(db, subscriberId, companyId).Where(x => x.Kind == kind && x.DocumentType == documentType);
        var selected = input.TemplateId is Guid id ? await matching.SingleOrDefaultAsync(x => x.Id == id, ct) : null;
        if (input.TemplateId is not null && selected is null) return TenantAccess.Missing();
        var current = await matching.SingleOrDefaultAsync(x => x.IsDefault, ct);
        if (current?.Id == selected?.Id) return Results.NoContent();
        if (current is not null)
        {
            current.IsDefault = false;
            await db.SaveChangesAsync(ct);
        }
        if (selected is not null) selected.IsDefault = true;
        db.AuditSettings("CompanyTemplateDefaultChanged", http.UserId(), subscriberId, companyId, selected?.Id ?? companyId, null,
            (documentType == "invoice" ? "Default Sales Invoice email template" : "Default Credit Memo email template",
                current?.Name ?? "Built-in email", selected?.Name ?? "Built-in email"));
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static IResult FixedLayout() => ApiSupport.Problem(403, "The shared PDF layout is managed by eFiscal.");

    private static IResult PreviewEmail(string documentType, PreviewInput input)
    {
        if (!TemplateRules.ValidType("email", documentType)) return TenantAccess.Missing();
        return TemplateRules.ValidEmail(input.Email) ? Results.Ok(TemplateRules.RenderSample(input.Email, documentType)) : InvalidTemplate();
    }

    private static async Task<IResult> TestSender(Guid subscriberId, Guid companyId, HttpContext http, EfiscalDbContext db,
        ICompanyMailSampleSink sink, DevelopmentMailPolicy mail, CancellationToken ct)
    {
        var row = await db.CompanyEmailSettings.FindAsync([subscriberId, companyId], ct);
        var profile = row is null ? null : JsonSerializer.Deserialize<SenderProfile>(row.ProfileJson, TemplateRules.Json);
        if (profile is not { Provider: "platform" } || !mail.AcceptsAddress(profile.SenderEmail))
            return ApiSupport.Problem(409, "Save an eligible platform sender before testing.");
        return await TestEmail(subscriberId, companyId, "invoice", new(TemplateRules.Defaults("invoice").Email),
            http, db, sink, ct);
    }

    private static async Task<IResult> TestEmail(Guid subscriberId, Guid companyId, string documentType, PreviewInput input,
        HttpContext http, EfiscalDbContext db, ICompanyMailSampleSink sink, CancellationToken ct)
    {
        if (!TemplateRules.ValidType("email", documentType)) return TenantAccess.Missing();
        if (!await LocalSampleAllowed(subscriberId, db, sink, ct)) return ApiSupport.Problem(403, "Local test email is unavailable");
        if (!TemplateRules.ValidEmail(input.Email)) return InvalidTemplate();
        try
        {
            await sink.WriteAsync(companyId, documentType, TemplateRules.RenderSample(input.Email, documentType), ct);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            db.Audit("CompanyEmailSampleFailed", http.UserId(), subscriberId, companyId);
            await db.SaveChangesAsync(ct);
            return ApiSupport.Problem(503, "The local test mailbox could not be written");
        }
        db.Audit("CompanyEmailSampleWritten", http.UserId(), subscriberId, companyId);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { status = "LocalPreviewWritten", recipient = "customer@example.test", sentExternally = false });
    }

    private static string? Serialize(string kind, TemplateInput input)
    {
        if (!ApiSupport.Text(input.Name, 100) || input.Name.Any(char.IsControl)) return null;
        if (kind == "email" && input.Layout is null && TemplateRules.ValidEmail(input.Email))
            return JsonSerializer.Serialize(input.Email, TemplateRules.Json);
        if (kind == "pdf" && input.Email is null && TemplateRules.ValidLayout(input.Layout))
            return JsonSerializer.Serialize(input.Layout, TemplateRules.Json);
        return null;
    }

    private static async Task AddVersion(CompanyTemplate template, string name, string content, string action,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        var priorName = template.CurrentVersion == 0 ? null : template.Name;
        var priorVersion = template.CurrentVersion == 0 ? null : template.CurrentVersion.ToString();
        template.Name = name;
        template.UpdatedAt = DateTimeOffset.UtcNow;
        template.CurrentVersion++;
        db.CompanyTemplateVersions.Add(new CompanyTemplateVersion
        {
            SubscriberId = template.SubscriberId, CompanyId = template.CompanyId, TemplateId = template.Id,
            Version = template.CurrentVersion, Name = name, ContentJson = content, CreatedAt = template.UpdatedAt, CreatedBy = http.UserId()
        });
        db.AuditSettings(action, http.UserId(), template.SubscriberId, template.CompanyId, template.Id, null,
            ("Template name", priorName, template.Name), ("Template version", priorVersion, template.CurrentVersion.ToString()));
        await db.SaveChangesAsync(ct);
    }

    private static IQueryable<CompanyTemplate> InScope(EfiscalDbContext db, Guid subscriber, Guid company) =>
        db.CompanyTemplates.Where(x => x.SubscriberId == subscriber && x.CompanyId == company);

    private static IQueryable<CompanyTemplateVersion> Versions(EfiscalDbContext db, CompanyTemplate template) =>
        db.CompanyTemplateVersions.Where(x => x.SubscriberId == template.SubscriberId && x.CompanyId == template.CompanyId && x.TemplateId == template.Id);

    private static object Info(CompanyTemplate template) => new
    {
        template.Id, template.Kind, template.DocumentType, template.Name, template.IsDefault, template.CurrentVersion, template.UpdatedAt
    };

    private static IResult InvalidTemplate() =>
        ApiSupport.Invalid("template", "Check the name, text lengths, allowed variables, and layout values. Markup and executable content are not accepted.");
    private static IResult Conflict() => ApiSupport.Problem(409, "The configuration changed. Reload the saved version before editing.");
}
