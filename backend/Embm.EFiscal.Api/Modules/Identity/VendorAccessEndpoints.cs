using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.MasterData;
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
    }

    private static IQueryable<User> DemoUsers(EfiscalDbContext db) =>
        db.Users.Where(x => x.DevelopmentFixture && x.Identity.NormalizedEmail.EndsWith("@EXAMPLE.TEST") &&
            (x.Kind == IdentityKind.Vendor || x.Kind == IdentityKind.Regulator));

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
        var permissions = await db.VendorConnectorGrants.AsNoTracking().Where(x => x.UserId == id)
            .OrderBy(x => x.Permission).Select(x => x.Permission).ToArrayAsync(ct);
        var audit = await db.SecurityAudits.AsNoTracking().Where(x => x.TargetId == id && x.Action.StartsWith("AccessAdministration."))
            .OrderByDescending(x => x.Id).Take(50).Select(x => new { x.ActorId, x.Action, x.At }).ToArrayAsync(ct);
        return Results.Ok(new
        {
            user = UserSummary(user.Id, user.FullName, user.Email, user.Kind, user.Status),
            sessions, permissions, audit, canManage = id != http.UserId()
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
