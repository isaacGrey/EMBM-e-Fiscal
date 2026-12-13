using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.Identity;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Reporting;

internal static partial class RegulatorAccess
{
    private static Task<Batch> ModulePage(EfiscalDbContext db, string category, Guid subscriber, Guid company,
        Guid? branch, string district, DateOnly through, IQueryable<FiscalDocument> docs, string? masterKind, int page, CancellationToken ct)
    {
        var districts = RegisteredRdos(db, subscriber, company, category == "connections" ? TenantEndpoints.ManilaDate() : through);
        var branchIds = db.Branches.Where(b => b.SubscriberId == subscriber && b.CompanyId == company &&
            (!branch.HasValue || b.Id == branch) && districts.Where(a => a.BranchId == null || a.BranchId == b.Id)
                .OrderByDescending(a => a.BranchId.HasValue).ThenByDescending(a => a.EffectiveFrom).ThenBy(a => a.Id)
                .Select(a => a.Code).FirstOrDefault() == district).Select(b => b.Id);
        return category switch
        {
            "master-data" => MasterPage(db, subscriber, company, masterKind, page, ct),
            "users" => Page(from member in db.SubscriberMemberships
                join user in db.Users on member.UserId equals user.Id
                where member.SubscriberId == subscriber && user.Kind == IdentityKind.Customer &&
                    (member.RoleId == Permissions.Owner || db.CompanyMemberships.Any(x =>
                        x.SubscriberId == subscriber && x.CompanyId == company && x.UserId == user.Id))
                orderby user.FullName, user.Id
                select new { user.FullName, role = member.RoleId, status = db.CompanyMemberships.Any(x =>
                    x.SubscriberId == subscriber && x.CompanyId == company && x.UserId == user.Id && x.SuspendedAt != null)
                        ? "Company access suspended" : user.Status.ToString() }, page, ct),
            "connections" => Page(db.ExternalConnections.Where(x => x.SubscriberId == subscriber && x.CompanyId == company &&
                    (!x.BranchId.HasValue || branchIds.Contains(x.BranchId.Value)))
                .OrderBy(x => x.ResourceType).ThenBy(x => x.Id)
                .Select(x => new { x.ResourceType, x.Status, x.MappingStatus, x.MappingVersion, x.LastSuccessfulTest }), page, ct),
            "templates" => Page(db.CompanyTemplates.Where(x => x.SubscriberId == subscriber && x.CompanyId == company)
                .OrderBy(x => x.DocumentType).ThenBy(x => x.Kind).ThenBy(x => x.Name).ThenBy(x => x.Id)
                .Select(x => new { x.DocumentType, x.Kind, x.Name, x.IsDefault, x.CurrentVersion, x.UpdatedAt }), page, ct),
            "delivery" => Page(docs.OrderByDescending(x => x.Date).ThenBy(x => x.Id).Select(x => new
            {
                x.Number, x.Date, x.Type, x.Processing.Rendering, x.Processing.ElectronicDelivery, x.Processing.Accounting
            }), page, ct),
            "numbering" => Page(db.DocumentNumberSeries.Where(x => x.SubscriberId == subscriber && x.CompanyId == company &&
                    x.EffectiveFrom <= through && (x.BranchId.HasValue ? branchIds.Contains(x.BranchId.Value) :
                        !branch.HasValue && districts.Any(a => a.BranchId == null && a.Code == district)))
                .OrderBy(x => x.Type).ThenByDescending(x => x.EffectiveFrom).ThenByDescending(x => x.Revision).ThenBy(x => x.Id)
                .Select(x => new { x.Type, x.Prefix, x.Digits, x.InitialNumber, x.NextNumber, x.Revision, x.EffectiveFrom,
                    branchCode = db.Branches.Where(b => b.SubscriberId == subscriber && b.CompanyId == company && b.Id == x.BranchId)
                        .Select(b => b.Code).FirstOrDefault() }), page, ct),
            "authorizations" => Page(from authorization in db.Set<RegulatoryAuthorization>()
                join version in db.Set<RegulatoryAuthorizationVersion>() on
                    new { authorization.SubscriberId, authorization.CompanyId, AuthorizationId = authorization.Id } equals
                    new { version.SubscriberId, version.CompanyId, version.AuthorizationId }
                where authorization.SubscriberId == subscriber && authorization.CompanyId == company &&
                    branchIds.Contains(authorization.BranchId) && version.EffectiveFrom <= through
                orderby version.EffectiveFrom descending, authorization.Id, version.Number descending
                select new { authorization.Kind, authorization.DocumentType, version.Reference, version.Authority,
                    version.Number, version.EffectiveFrom, version.ExpiresOn }, page, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };
    }

    private static async Task<Batch> MasterPage(EfiscalDbContext db, Guid subscriber, Guid company, string? kind, int page, CancellationToken ct)
    {
        var records = await db.MasterRecords.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company &&
                (kind == null || x.Kind == kind))
            .OrderBy(x => x.Kind).ThenBy(x => x.Code).ThenBy(x => x.Id).Skip((page - 1) * PageSize).Take(PageSize + 1)
            .Select(x => new { x.Kind, x.Code, x.Name, x.Active, x.Revision, x.UpdatedAt, x.Data }).ToArrayAsync(ct);
        return new(records.Take(PageSize).Select(x => new { x.Kind, x.Code, x.Name, x.Active, x.Revision, x.UpdatedAt,
            details = MasterDetails(x.Kind, x.Data) }).ToArray(), records.Length > PageSize);
    }

    private static string MasterDetails(string kind, JsonElement data)
    {
        var fields = kind switch
        {
            "customers" => new[] { ("Classification", "classification"), ("TIN", "tin"), ("Registration", "registeredName") },
            "items" => new[] { ("Item type", "itemType"), ("Price", "price") },
            "accounts" => new[] { ("Account type", "accountType"), ("Normal balance", "normalBalance") },
            "tax-groups" => new[] { ("Class", "classification"), ("Treatment", "treatment"), ("Effective from", "effectiveFrom") },
            "discount-groups" => new[] { ("Category", "category"), ("Method", "method"), ("Rate or amount", "amount"), ("Scope", "scope") },
            "payment-terms" => new[] { ("Method", "method"), ("Days", "days") },
            "currencies" => new[] { ("Precision", "precision") },
            _ => Array.Empty<(string, string)>()
        };
        var details = new List<string>();
        if (data.ValueKind != JsonValueKind.Object) return "";
        foreach (var (label, field) in fields)
            if (data.TryGetProperty(field, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                details.Add(label + " " + value);
        if (kind == "tax-groups" && data.TryGetProperty("components", out var components) && components.ValueKind == JsonValueKind.Array)
        {
            foreach (var component in components.EnumerateArray())
                if (component.ValueKind == JsonValueKind.Object && component.TryGetProperty("kind", out var name) &&
                    name.ValueKind == JsonValueKind.String && component.TryGetProperty("rate", out var rate) &&
                    rate.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                    details.Add(name.GetString() + " " + rate + "%");
        }
        return string.Join(" · ", details);
    }
}
