using System.Security.Cryptography;
using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Identity;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Reporting;

internal static class VendorRegulatorAccess
{
    internal const string Manage = "Regulator.ManageDevelopmentAccess";
    private const int EvidenceLimit = 2 * 1024 * 1024;
    private const int GrantRequestLimit = EvidenceLimit + 16 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed record ProvisionInput(string Email, string FullName, string Password, string? RdoCode, bool UseCompanyGrants = false);
    private sealed record GrantInput(Guid UserId, Guid? BranchId, string? RdoCode,
        string[] Categories, bool CanExport, string Reference, DateTimeOffset StartsAt, DateTimeOffset ExpiresAt);

    internal static void MapVendorRegulatorAccess(this WebApplication app)
    {
        if (!RegulatorAccess.Enabled(app.Environment, app.Configuration)) return;
        var group = app.MapGroup("/api/vendor/companies/{subscriber:guid}/{company:guid}/bir-access")
            .RequireAuthorization("vendor").AddEndpointFilter(ApiSupport.Protect)
            .RequireRateLimiting("connector-operation").WithTags("Development regulator administration");
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var db = http.RequestServices.GetRequiredService<EfiscalDbContext>();
            var ct = http.RequestAborted;
            if (!await db.VendorConnectorGrants.AnyAsync(x => x.UserId == http.UserId() && x.Permission == Manage, ct))
                return ApiSupport.Problem(403, "Regulator access administration permission is required.");
            if (!Guid.TryParse(http.Request.RouteValues["subscriber"]?.ToString(), out var subscriber) ||
                !Guid.TryParse(http.Request.RouteValues["company"]?.ToString(), out var company) ||
                !await db.Subscribers.AnyAsync(x => x.Id == subscriber && x.DevelopmentFixture, ct) ||
                !await db.TaxpayerProfiles.AnyAsync(x => x.SubscriberId == subscriber && x.CompanyId == company, ct))
                return Results.NotFound();
            return await next(context);
        });
        group.MapGet("", List);
        group.MapPost("/identities", Provision);
        group.MapPost("/grants", Grant).WithMetadata(new RequestSizeLimitAttribute(GrantRequestLimit),
            new RequestFormLimitsAttribute { MultipartBodyLengthLimit = GrantRequestLimit, ValueLengthLimit = 4096 });
        group.MapGet("/grants/{id:guid}/evidence", DownloadEvidence);
        group.MapPost("/grants/{id:guid}/revoke", Revoke);
    }

    private static async Task<IResult> List(Guid subscriber, Guid company, int? page, EfiscalDbContext db, CancellationToken ct)
    {
        var number = Math.Clamp(page ?? 1, 1, 10000);
        var districts = RegulatorAccess.RegisteredRdos(db, subscriber, company, TenantEndpoints.ManilaDate());
        var companyRdo = await districts.Where(x => x.BranchId == null).OrderByDescending(x => x.EffectiveFrom).ThenBy(x => x.Id)
            .Select(x => x.Code).FirstOrDefaultAsync(ct);
        var branches = await db.Branches.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company)
            .OrderBy(x => x.Code).Select(x => new { x.Id, x.Code, x.Name,
                rdoCode = districts.Where(rdo => rdo.BranchId == x.Id).OrderByDescending(rdo => rdo.EffectiveFrom)
                    .ThenBy(rdo => rdo.Id).Select(rdo => rdo.Code).FirstOrDefault() ?? companyRdo }).ToArrayAsync(ct);
        var codes = branches.Select(x => x.rdoCode).Append(companyRdo).Where(x => x != null).Distinct().ToArray();
        var users = await (from identity in db.UserIdentities.AsNoTracking()
            where identity.User.Kind == IdentityKind.Regulator && identity.User.DevelopmentFixture
            join scope in db.Set<RegulatorRestriction>().AsNoTracking() on identity.UserId equals scope.UserId into scopes
            from scope in scopes.DefaultIfEmpty()
            where scope == null || (scope.RdoCode != null ? codes.Contains(scope.RdoCode) :
                scope.SubscriberId == subscriber && scope.CompanyId == company)
            orderby identity.NormalizedEmail
            select new { identity.UserId, identity.Email, identity.User.FullName, status = identity.User.Status.ToString(),
                scope = scope == null ? "grant" : scope.RdoCode == null ? "company" : "rdo", rdoCode = scope == null ? null : scope.RdoCode })
            .ToArrayAsync(ct);
        var items = await db.Set<RegulatorGrant>().AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company)
            .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).Skip((number - 1) * 25).Take(26)
            .Select(x => new { x.Id, x.UserId, x.SubscriberId, x.CompanyId, x.BranchId, x.RdoCode, x.Categories,
                x.CanExport, x.Reference, x.StartsAt, x.ExpiresAt, x.CreatedBy, x.CreatedAt, x.RevokedAt,
                evidence = db.Set<RegulatorGrantEvidence>().Where(file => file.SubscriberId == subscriber && file.CompanyId == company && file.GrantId == x.Id)
                    .Select(file => new { file.Filename, file.Sha256 }).SingleOrDefault()
            }).ToArrayAsync(ct);
        var companyName = await db.Companies.Where(x => x.SubscriberId == subscriber && x.Id == company)
            .Select(x => x.RegisteredName).SingleAsync(ct);
        return Results.Ok(new { companyName, companyRdo, branches, users, categories = RegulatorAccess.Categories,
            items = items.Take(25), page = number, hasMore = items.Length > 25 });
    }

    private static async Task<IResult> Provision(Guid subscriber, Guid company, ProvisionInput input, EfiscalDbContext db,
        IPasswordHasher<User> hasher, HttpContext http, CancellationToken ct)
    {
        if (!ApiSupport.Email(input.Email) || !input.Email.Trim().EndsWith("@example.test", StringComparison.OrdinalIgnoreCase) ||
            !ApiSupport.Text(input.FullName, 100) || !IdentitySecurity.ValidPassword(input.Password))
            return ApiSupport.Invalid("identity", "Use an example.test address, a fictional name and a valid password.");

        var rdo = string.IsNullOrWhiteSpace(input.RdoCode) ? null : input.RdoCode.Trim().ToUpperInvariant();
        if (rdo is not null && (input.UseCompanyGrants || !await RegulatorAccess.RegisteredRdos(db, subscriber, company, TenantEndpoints.ManilaDate())
            .AnyAsync(x => x.Code == rdo, ct)))
            return ApiSupport.Invalid("rdoCode", "Choose an RDO registered to this company or its branches.");
        var user = IdentitySecurity.CreateUser(hasher, input.Email.Trim(), input.FullName.Trim(), "", input.Password, verified: true);
        user.Kind = IdentityKind.Regulator;
        user.DevelopmentFixture = true;
        db.Users.Add(user);
        if (!input.UseCompanyGrants)
            db.Add(new RegulatorRestriction { UserId = user.Id, RdoCode = rdo,
                SubscriberId = rdo is null ? subscriber : null, CompanyId = rdo is null ? company : null });
        db.Audit("Regulator.FixtureBootstrapped", http.UserId(), subscriber, user.Id, company);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException error) when (ApiSupport.IsUniqueViolation(error))
        {
            return ApiSupport.Problem(409, "This address is already registered.");
        }
        return Results.Ok(new { userId = user.Id });
    }

    private static async Task<IResult> Grant(Guid subscriber, Guid company, EfiscalDbContext db,
        HttpContext http, CancellationToken ct)
    {
        var request = http.Request;
        GrantInput? input;
        IFormFile? attachment = null;
        try
        {
            if (request.HasFormContentType)
            {
                var form = await request.ReadFormAsync(ct);
                input = JsonSerializer.Deserialize<GrantInput>(form["metadata"].ToString(), JsonOptions);
                if (form.Files.Count != 1 || form.Files.GetFile("evidence") is not { Length: > 0 and <= EvidenceLimit } file)
                    return ApiSupport.Invalid("evidence", "Upload one fictional authorization PDF up to 2 MiB.");
                attachment = file;
            }
            else if (request.HasJsonContentType()) input = await request.ReadFromJsonAsync<GrantInput>(ct);
            else return ApiSupport.Invalid("grant", "Provide JSON grant details or multipart grant details with a PDF.");
        }
        catch (Exception error) when (error is InvalidDataException or JsonException or BadHttpRequestException)
        {
            return ApiSupport.Invalid("grant", "Invalid assignment details or evidence.");
        }

        var now = DateTimeOffset.UtcNow;
        if (input is null || input.Categories is not { Length: > 0 } || input.Categories.Length > RegulatorAccess.Categories.Length ||
            input.Categories.Distinct().Count() != input.Categories.Length || !input.Categories.All(RegulatorAccess.Categories.Contains) ||
            !ApiSupport.Text(input.Reference, 160) || input.StartsAt >= input.ExpiresAt ||
            input.ExpiresAt <= now || input.ExpiresAt > now.AddDays(90))
            return ApiSupport.Invalid("grant", "Choose categories, an authorization reference and an expiration within 90 days.");

        if (!await db.Users.AnyAsync(x => x.Id == input.UserId && x.Kind == IdentityKind.Regulator &&
            x.DevelopmentFixture && x.Status == IdentityStatus.Verified, ct))
            return Results.NotFound();
        if (input.BranchId.HasValue && !await db.Branches.AnyAsync(x => x.SubscriberId == subscriber &&
            x.CompanyId == company && x.Id == input.BranchId, ct))
            return ApiSupport.Invalid("branchId", "Choose a branch in the selected company.");
        if (input.BranchId.HasValue && input.Categories.Any(RegulatorAccess.CompanyCategories.Contains))
            return ApiSupport.Invalid("categories", "Choose company-level scope for master data, users, connections or templates.");
        await using var transaction = await db.LockSubscriberAsync(subscriber, ct);
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(input.StartsAt, "Asia/Manila").DateTime);
        var rdo = await RegulatorAccess.RegisteredRdos(db, subscriber, company, date)
            .Where(x => x.BranchId == null || x.BranchId == input.BranchId)
            .OrderByDescending(x => x.BranchId.HasValue).ThenByDescending(x => x.EffectiveFrom).ThenBy(x => x.Id)
            .Select(x => x.Code).FirstOrDefaultAsync(ct);
        if (rdo is null) return ApiSupport.Invalid("rdoCode", "Register an effective RDO for the company or branch before assigning access.");
        if (!string.IsNullOrWhiteSpace(input.RdoCode) && !string.Equals(rdo, input.RdoCode.Trim(), StringComparison.OrdinalIgnoreCase))
            return ApiSupport.Invalid("rdoCode", "The RDO must match the selected company's or branch's registration on the effective date.");
        if (await db.Set<RegulatorRestriction>().AnyAsync(x => x.UserId == input.UserId &&
            (x.RdoCode != null ? x.RdoCode != rdo : x.SubscriberId != subscriber || x.CompanyId != company), ct))
            return ApiSupport.Invalid("userId", "This user's restriction does not allow the selected company or RDO.");

        var grant = new RegulatorGrant { UserId = input.UserId, SubscriberId = subscriber, CompanyId = company,
            BranchId = input.BranchId, RdoCode = rdo, StartsAt = input.StartsAt.ToUniversalTime(),
            ExpiresAt = input.ExpiresAt.ToUniversalTime(), Reference = input.Reference.Trim(),
            Categories = input.Categories, CanExport = input.CanExport, CreatedBy = http.UserId(), CreatedAt = now };
        if (attachment is not null)
        {
            var filename = Path.GetFileName(attachment.FileName.Replace('\\', '/'));
            using var buffer = new MemoryStream((int)attachment.Length);
            await attachment.CopyToAsync(buffer, ct);
            var bytes = buffer.ToArray();
            const string pdf = "application/pdf";
            if (!ApiSupport.Text(filename, 180) || filename.Any(char.IsControl) ||
                RegulatoryAuthorizations.EvidenceType(filename, bytes) != pdf)
                return ApiSupport.Invalid("evidence", "Upload a PDF with a valid filename.");
            if (!RegulatoryEvidenceScan.Allows(http, true, RegulatoryEvidenceScan.Inspect(http, true, bytes, pdf)))
                return ApiSupport.Problem(409, "Evidence is unavailable pending safe scanning.");
            db.Add(new RegulatorGrantEvidence { SubscriberId = subscriber, CompanyId = company, GrantId = grant.Id,
                Filename = filename, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)), Content = bytes });
        }
        db.Add(grant);
        db.Audit("Regulator.FixtureGrantIssued", http.UserId(), subscriber, grant.Id, company);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { grant.Id });
    }

    private static async Task<IResult> DownloadEvidence(Guid subscriber, Guid company, Guid id, HttpContext http,
        EfiscalDbContext db, CancellationToken ct)
    {
        var file = await db.Set<RegulatorGrantEvidence>().AsNoTracking().SingleOrDefaultAsync(x => x.SubscriberId == subscriber &&
            x.CompanyId == company && x.GrantId == id, ct);
        if (file is null) return Results.NotFound();
        if (Convert.ToHexString(SHA256.HashData(file.Content)) != file.Sha256)
            return ApiSupport.Problem(409, "Evidence integrity check failed.");
        if (!RegulatoryEvidenceScan.Allows(http, true, RegulatoryEvidenceScan.Inspect(http, true, file.Content, "application/pdf")))
            return ApiSupport.Problem(409, "Evidence is unavailable pending safe scanning.");
        db.Audit("Regulator.FixtureGrantEvidenceDownloaded", http.UserId(), subscriber, id, company);
        await db.SaveChangesAsync(ct);
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(file.Content, "application/octet-stream", file.Filename);
    }

    private static async Task<IResult> Revoke(Guid subscriber, Guid company, Guid id, EfiscalDbContext db,
        HttpContext http, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var updated = await db.Set<RegulatorGrant>().Where(x => x.Id == id && x.SubscriberId == subscriber &&
            x.CompanyId == company && x.RevokedAt == null).ExecuteUpdateAsync(change => change.SetProperty(x => x.RevokedAt, now), ct);
        if (updated == 0) return Results.NotFound();
        db.Audit("Regulator.FixtureGrantRevoked", http.UserId(), subscriber, id, company);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
