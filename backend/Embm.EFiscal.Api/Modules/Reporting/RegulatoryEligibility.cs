using Embm.EFiscal.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Reporting;

internal static class RegulatoryEligibility
{
    internal static DateOnly ManilaDate(DateTimeOffset? instant = null) => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTimeBySystemTimeZoneId(instant ?? DateTimeOffset.UtcNow, "Asia/Manila").DateTime);

    internal const string IssuanceApproval = "Regulatory:ProductionIssuanceApproval";
    internal const string RequireIssuanceApproval = "Regulatory:RequireDocumentIssuanceApproval";

    internal static bool PlatformManagesIssuance(IWebHostEnvironment environment, IConfiguration configuration) =>
        environment.IsProduction() && !configuration.GetValue<bool>(RequireIssuanceApproval);

    internal static async Task<bool> CanIssue(EfiscalDbContext db, Guid subscriber, Guid company, Guid branch,
        string documentType, DateOnly documentDate, DateOnly issuanceDate, string? permitNumber, CancellationToken ct)
    {
        var candidates = await Candidates(db, subscriber, company, branch, documentType, ct);
        return candidates.Any(candidate => candidate.Kind == "PermitToIssue" &&
            candidate.IsCurrent(documentDate) && candidate.IsCurrent(issuanceDate) &&
            (documentType == "CreditMemo" || string.Equals(candidate.Reference, permitNumber, StringComparison.OrdinalIgnoreCase)));
    }

    internal static async Task<object> Evaluate(EfiscalDbContext db, Guid subscriber, Guid company, Guid branch, string documentType,
        bool issuanceAllowed, bool platformManaged, CancellationToken ct)
    {
        var date = ManilaDate();
        var candidates = await Candidates(db, subscriber, company, branch, documentType, ct);
        return new
        {
            policyVersion = platformManaged ? "platform-managed-issuance-v1" : issuanceAllowed ? "authorized-issuance-v1" : "preparation-only-v1", evaluatedOn = date,
            issuance = issuanceAllowed ? "Authorized" : platformManaged ? "PlatformManaged" : "Disabled",
            preparation = "InternalPreparationOnly", transmission = "Disabled",
            applicableAuthorizations = candidates.Where(x => x.IsCurrent(date)),
            expiredAuthorizations = candidates.Where(x => x.ExpiresOn < date).Select(x => new { x.Id, x.Kind }),
            evidenceLimitations = candidates.Where(x => !x.IsCurrent(date)),
            missingRequirements = issuanceAllowed || platformManaged ? Array.Empty<string>() : new[] { "Current issuance authorization for this company, branch and document type" },
            blockingReasons = issuanceAllowed || platformManaged ? new[] { "Live government transmission is disabled" }
                : new[] { "Production issuance is disabled", "Live government transmission is disabled" }
        };
    }

    internal sealed record Candidate(Guid Id, string Kind, int Number, string Reference, DateOnly EffectiveFrom, DateOnly? ExpiresOn, string? Decision)
    {
        internal bool IsCurrent(DateOnly date) => EffectiveFrom <= date && (ExpiresOn == null || ExpiresOn >= date) &&
            Decision == "ExternalAuthorizationDocumented";
    }

    internal static Task<Candidate[]> Candidates(EfiscalDbContext db, Guid subscriber, Guid company, Guid branch, string documentType, CancellationToken ct)
    {
        var versions = db.Set<RegulatoryAuthorizationVersion>().AsNoTracking()
            .Where(x => x.SubscriberId == subscriber && x.CompanyId == company);
        var reviews = db.Set<RegulatoryAuthorizationReview>().AsNoTracking()
            .Where(x => x.SubscriberId == subscriber && x.CompanyId == company);
        return db.Set<RegulatoryAuthorization>().AsNoTracking()
            .Where(x => x.SubscriberId == subscriber && x.CompanyId == company && x.BranchId == branch && x.DocumentType == documentType)
            .Select(x => new
            {
                x.Id, x.Kind,
                version = versions.Where(v => v.AuthorizationId == x.Id).OrderByDescending(v => v.Number).First()
            })
            .OrderBy(x => x.Kind).ThenBy(x => x.Id)
            .Select(x => new Candidate(
                x.Id, x.Kind, x.version.Number, x.version.Reference, x.version.EffectiveFrom, x.version.ExpiresOn,
                reviews.Where(r => r.AuthorizationId == x.Id && r.Number == x.version.Number)
                    .OrderByDescending(r => r.Sequence).Select(r => r.Decision).FirstOrDefault()))
            .ToArrayAsync(ct);
    }
}
