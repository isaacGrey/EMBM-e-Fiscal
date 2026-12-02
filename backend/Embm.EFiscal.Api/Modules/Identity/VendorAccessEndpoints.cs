using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Identity;

internal static class VendorAccessEndpoints
{
    public const string Manage = "Access.ManageDevelopmentUsers";

    public static void MapVendorAccess(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment()) return;

        var access = app.MapGroup("/api/vendor/access").RequireAuthorization("vendor").WithTags("Development access administration");
        access.AddEndpointFilter(ApiSupport.Protect);
        access.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var db = http.RequestServices.GetRequiredService<EfiscalDbContext>();
            return await db.VendorConnectorGrants.AnyAsync(x => x.UserId == http.UserId() && x.Permission == Manage, http.RequestAborted)
                ? await next(context)
                : ApiSupport.Problem(403, "Access administration permission is required.");
        });
        access.MapGet("/financial-rules", () => Results.Ok(RegulatoryCatalog.Rules));
        access.MapGet("/users", List);
        access.MapGet("/users/{id:guid}", Detail);
        access.MapPost("/users/{id:guid}/sessions/{sessionId:guid}/revoke", Revoke);
        access.MapPost("/users/{id:guid}/status", SetStatus);
        access.MapPut("/users/{id:guid}/memberships/{subscriber:guid}", AssignMembership);
    }

    // The administrative surface is restricted to fictional accounts on the development instance.
    private static IQueryable<User> DemoUsers(EfiscalDbContext db) =>
        db.Users.Where(x => x.Identity.NormalizedEmail.EndsWith("@EXAMPLE.TEST") &&
            (x.DevelopmentFixture || db.SubscriberMemberships.Any(m => m.UserId == x.Id &&
                db.Subscribers.Any(s => s.Id == m.SubscriberId && s.DevelopmentFixture))));

    private static async Task<IResult> List(string? q, int? page, EfiscalDbContext db, CancellationToken ct)
    {
        var search = (q ?? "").Trim();
        if (search.Length > 120) return ApiSupport.Invalid("q", "Use at most 120 characters.");
        var users = DemoUsers(db).AsNoTracking();
        if (search.Length > 0)
        {
            var normalized = search.ToUpperInvariant();
            users = users.Where(x => x.Identity.NormalizedEmail.Contains(normalized));
        }
        var number = Math.Clamp(page ?? 1, 1, 10000);
        var items = await users.OrderBy(x => x.Identity.NormalizedEmail).ThenBy(x => x.Id)
            .Skip((number - 1) * 25).Take(26)
            .Select(x => new { x.Id, x.FullName, x.Identity.Email, x.Kind, x.Status })
            .ToArrayAsync(ct);
        return Results.Ok(new
        {
            items = items.Take(25).Select(x => UserSummary(x.Id, x.FullName, x.Email, x.Kind, x.Status)),
            page = number,
            hasMore = items.Length > 25
        });
    }

    private static async Task<IResult> Detail(Guid id, EfiscalDbContext db, HttpContext http, CancellationToken ct)
    {
        var user = await DemoUsers(db).AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.Id, x.FullName, x.Identity.Email, x.Kind, x.Status }).SingleOrDefaultAsync(ct);
        if (user is null) return Results.NotFound();

        var now = DateTimeOffset.UtcNow;
        var sessions = await db.Sessions.AsNoTracking().Where(s => s.UserId == id && s.ExpiresAt > now && s.RevokedAt == null &&
                db.UserIdentities.Any(x => x.UserId == id && x.SecurityStamp == s.SecurityStamp))
            .OrderByDescending(x => x.CreatedAt).Take(100).Select(x => new { x.Id, x.CreatedAt, x.ExpiresAt }).ToArrayAsync(ct);
        var memberships = await (from member in db.SubscriberMemberships.AsNoTracking()
                                 join subscriber in db.Subscribers on member.SubscriberId equals subscriber.Id
                                 where member.UserId == id && subscriber.DevelopmentFixture
                                 orderby subscriber.Name, subscriber.Id
                                 select new
                                 {
                                     member.SubscriberId, subscriber.Name, member.RoleId,
                                     editable = subscriber.Status == CommercialStatus.Active && member.RoleId != Permissions.Owner
                                 }).ToArrayAsync(ct);
        var editableSubscribers = memberships.Where(x => x.editable).Select(x => x.SubscriberId).ToArray();
        var companyChoices = await db.Companies.AsNoTracking().Where(x => editableSubscribers.Contains(x.SubscriberId))
            .OrderBy(x => x.Code).Select(x => new { x.Id, x.SubscriberId, x.Code, x.RegisteredName }).ToArrayAsync(ct);
        var roles = Permissions.Roles.Where(x => Permissions.CanAssign(Permissions.Owner, x.Id))
            .Select(x => new { id = x.Id, name = x.Name, grants = x.Grants.Order() });
        var scopedSubscribers = memberships.Select(x => x.SubscriberId).ToArray();
        var companies = await db.CompanyMemberships.AsNoTracking().Where(x => x.UserId == id && scopedSubscribers.Contains(x.SubscriberId))
            .OrderBy(x => x.CompanyId).Select(x => new { x.SubscriberId, x.CompanyId }).ToArrayAsync(ct);
        var permissions = await db.VendorConnectorGrants.AsNoTracking().Where(x => x.UserId == id)
            .OrderBy(x => x.Permission).Select(x => x.Permission).ToArrayAsync(ct);
        var audit = await db.SecurityAudits.AsNoTracking().Where(x => x.TargetId == id && x.Action.StartsWith("AccessAdministration."))
            .OrderByDescending(x => x.Id).Take(50).Select(x => new { x.ActorId, x.Action, x.At }).ToArrayAsync(ct);
        return Results.Ok(new
        {
            user = UserSummary(user.Id, user.FullName, user.Email, user.Kind, user.Status),
            sessions, memberships, companies, companyChoices, roles, permissions, audit, canManage = id != http.UserId()
        });
    }

    private static object UserSummary(Guid id, string fullName, string email, IdentityKind kind, IdentityStatus status) =>
        new { id, fullName, email, kind = kind.ToString(), status = status.ToString() };

    private static async Task<IResult> Revoke(Guid id, Guid sessionId, EfiscalDbContext db, HttpContext http, CancellationToken ct)
    {
        if (id == http.UserId()) return ApiSupport.Problem(403, "Use Sign Out to end your own session.");
        if (!await DemoUsers(db).AnyAsync(x => x.Id == id, ct)) return Results.NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (!await db.Sessions.AnyAsync(x => x.Id == sessionId && x.UserId == id, ct)) return Results.NotFound();
        var now = DateTimeOffset.UtcNow;
        var changed = await db.Sessions.Where(x => x.Id == sessionId && x.UserId == id && x.RevokedAt == null && x.ExpiresAt > now)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.RevokedAt, now), ct);
        if (changed == 1)
        {
            db.Audit("AccessAdministration.SessionRevoked", http.UserId(), target: id);
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> AssignMembership(Guid id, Guid subscriber, RoleRequest input, EfiscalDbContext db,
        HttpContext http, CancellationToken ct)
    {
        await using var transaction = await db.LockSubscriberAsync(subscriber, ct);
        if (!await db.Subscribers.AnyAsync(x => x.Id == subscriber && x.DevelopmentFixture && x.Status == CommercialStatus.Active, ct)
            || !await DemoUsers(db).AnyAsync(x => x.Id == id && x.Kind == IdentityKind.Customer, ct))
            return Results.NotFound();
        return await TeamEndpoints.AssignLocked(subscriber, id, input, http.UserId(), "AccessAdministration.MembershipAssigned", db, ct);
    }

    private sealed record StatusInput(string? Status);

    private static async Task<IResult> SetStatus(Guid id, StatusInput input, EfiscalDbContext db, HttpContext http, CancellationToken ct)
    {
        if (id == http.UserId()) return ApiSupport.Problem(403, "A separate administrator must manage your access.");
        var requested = input.Status switch { "Suspended" => IdentityStatus.Suspended, "Verified" => IdentityStatus.Verified, _ => (IdentityStatus?)null };
        if (requested is null) return ApiSupport.Invalid("status", "Choose Suspended or Verified.");
        if (!await DemoUsers(db).AnyAsync(x => x.Id == id, ct)) return Results.NotFound();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var identity = await IdentitySecurity.LockAsync(db, id, ct);
        if (identity is null) return Results.NotFound();
        var user = identity.User;
        if (user.VerifiedAt is null || user.Status is not (IdentityStatus.Verified or IdentityStatus.Suspended))
            return ApiSupport.Problem(409, "Only verified or suspended accounts can use this status control.");
        if (user.Status != requested)
        {
            user.Status = requested.Value;
            identity.SecurityStamp = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            await db.Sessions.Where(x => x.UserId == id && x.RevokedAt == null && x.ExpiresAt > now)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.RevokedAt, now), ct);
            db.Audit("AccessAdministration." + requested, http.UserId(), target: id);
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }
}
