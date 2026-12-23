using System.Security.Claims;
using System.Security.Cryptography;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Billing;
using Embm.EFiscal.Api.Modules.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Embm.EFiscal.Api.Modules.Tenants;

public sealed record InviteRequest(string Email, string RoleId, Guid[] CompanyIds);
public sealed record CompanyAdministratorInvite(string Email, string RoleId = Permissions.Administrator, bool Reissue = false);
public sealed record RoleRequest(string RoleId, Guid[] CompanyIds);
public sealed record CompanyAccessStatus(bool? Suspended);
public sealed record InvitationRegistration(string Token, string FullName, string Mobile, string Password, string Confirmation, bool TermsAccepted,
    bool PrivacyAccepted, string? ActivationCode = null, string? Username = null, string? JobTitle = null, string? OfficePhone = null);
public sealed record InvitationAcceptance(string Token, string? ActivationCode = null);

public static class TeamEndpoints
{
    public static void MapTeam(this WebApplication app)
    {
        var team = app.MapGroup("/api/workspace/{subscriberId:guid}/team").RequireAuthorization("customer").WithTags("Team");
        team.AddEndpointFilter(ApiSupport.Protect);
        team.MapGet("/", Team);
        team.MapPost("/invitations", Invite).RequireRateLimiting("identity");
        team.MapPut("/members/{userId:guid}", Assign);
        team.MapDelete("/members/{userId:guid}", Remove);
        var companyTeam = app.MapGroup("/api/workspace/{subscriberId:guid}/companies/{companyId:guid}/team")
            .RequireAuthorization("customer").WithTags("Company team");
        companyTeam.AddEndpointFilter(ApiSupport.Protect);
        companyTeam.MapGet("/", CompanyTeam);
        companyTeam.MapPut("/members/{userId:guid}/status", SetCompanyAccessStatus);
        var links = app.MapGroup("/api/invitations").WithTags("Team");
        links.AddEndpointFilter(ApiSupport.Protect);
        links.MapPost("/accept", (InvitationAcceptance input, HttpContext http, EfiscalDbContext db, IPasswordHasher<User> hasher, CancellationToken ct) =>
            Accept(input.Token, input.ActivationCode, null, http, db, hasher, ct)).RequireAuthorization("customer").RequireRateLimiting("identity");
        links.MapPost("/register", (InvitationRegistration input, HttpContext http, EfiscalDbContext db, IPasswordHasher<User> hasher, CancellationToken ct) =>
            Accept(input.Token, input.ActivationCode, input, http, db, hasher, ct)).AllowAnonymous().RequireRateLimiting("identity");
    }

    private static async Task<IResult> Team(Guid subscriberId, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        var access = await TenantAccess.ResolveAsync(db, http, subscriberId, Permissions.UsersInvite, ct);
        if (access is null) return TenantAccess.Missing();
        var userId = http.UserId();
        var invitations = await db.Invitations.Where(i => i.SubscriberId == subscriberId && (access.IsOwner || i.InvitedById == userId))
            .OrderByDescending(x => x.ExpiresAt).Take(100).Select(x => new { x.Id, x.Email, x.RoleId, x.AcceptedAt, x.ExpiresAt }).ToListAsync(ct);
        var members = access.IsOwner ? await (
            from m in db.SubscriberMemberships
            join u in db.Users on m.UserId equals u.Id
            where m.SubscriberId == subscriberId
            orderby u.FullName
            select new { m.UserId, u.FullName, u.Identity.Email, m.RoleId,
                companyIds = db.CompanyMemberships.Where(c => c.SubscriberId == subscriberId && c.UserId == u.Id).Select(c => c.CompanyId).ToArray() })
            .ToListAsync(ct) : [];
        return Results.Ok(new { members, invitations, canManage = access.IsOwner,
            roles = Permissions.Roles.Where(role => Permissions.CanAssign(access.Role, role.Id))
                .Select(role => new { role.Id, role.Name, permissions = role.Grants }) });
    }

    private static async Task<IResult> CompanyTeam(Guid subscriberId, Guid companyId, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        var access = await TenantAccess.ResolveAsync(db, http, subscriberId, Permissions.UsersInvite, ct);
        if (access is null || !await TenantAccess.Companies(db, subscriberId, http.UserId(), access).AnyAsync(x => x.Id == companyId, ct))
            return TenantAccess.Missing();
        http.Response.Headers.CacheControl = "private, no-store";
        var members = await (
            from assignment in db.CompanyMemberships
            join member in db.SubscriberMemberships on new { assignment.SubscriberId, assignment.UserId } equals new { member.SubscriberId, member.UserId }
            join user in db.Users on member.UserId equals user.Id
            join role in db.Roles on member.RoleId equals role.Id
            where assignment.SubscriberId == subscriberId && assignment.CompanyId == companyId
            orderby user.FullName, user.Id
            select new { user.Id, user.FullName, member.RoleId, role.Name, assignment.SuspendedAt }).AsNoTracking().ToListAsync(ct);
        return Results.Ok(new { members = members.Select(member => new
        {
            userId = member.Id, member.FullName, role = member.Name, member.SuspendedAt,
            canChangeAccess = member.Id != http.UserId() && Permissions.CanAssign(access.Role, member.RoleId)
        }) });
    }

    private static async Task<IResult> SetCompanyAccessStatus(Guid subscriberId, Guid companyId, Guid userId, CompanyAccessStatus input,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (input.Suspended is not bool suspended) return ApiSupport.Invalid("suspended", "Specify whether to suspend company access.");
        var actor = http.UserId();
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        var access = await TenantAccess.ResolveAsync(db, http, subscriberId, Permissions.UsersInvite, ct);
        if (access is null || actor == userId || !await TenantAccess.Companies(db, subscriberId, actor, access).AnyAsync(x => x.Id == companyId, ct))
            return TenantAccess.Missing();
        var assignment = await db.CompanyMemberships.FindAsync([subscriberId, companyId, userId], ct);
        var member = await db.SubscriberMemberships.FindAsync([subscriberId, userId], ct);
        if (assignment is null || member is null || !Permissions.CanAssign(access.Role, member.RoleId)) return TenantAccess.Missing();
        if (suspended == assignment.SuspendedAt.HasValue) return Results.NoContent();
        if (suspended && member.RoleId == Permissions.Administrator &&
            await LosesLastAdministrator(db, subscriberId, userId, [companyId], ct))
            return LastAdministrator();

        assignment.SuspendedAt = suspended ? DateTimeOffset.UtcNow : null;
        if (suspended)
            await db.Sessions.Where(x => x.UserId == userId && x.ActiveSubscriberId == subscriberId && x.ActiveCompanyId == companyId)
                .ExecuteUpdateAsync(sessions => sessions.SetProperty(x => x.ActiveCompanyId, (Guid?)null)
                    .SetProperty(x => x.ActiveBranchId, (Guid?)null).SetProperty(x => x.ActiveSubscriberId, (Guid?)null), ct);
        db.Audit(suspended ? "CompanyAccessSuspended" : "CompanyAccessRestored", actor, subscriberId, userId, companyId);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static Task<bool> LosesLastAdministrator(EfiscalDbContext db, Guid subscriberId, Guid userId, Guid[] companyIds, CancellationToken ct)
    {
        var administrators =
            from assignment in db.CompanyMemberships
            join member in db.SubscriberMemberships on new { assignment.SubscriberId, assignment.UserId } equals new { member.SubscriberId, member.UserId }
            join user in db.Users on member.UserId equals user.Id
            where assignment.SubscriberId == subscriberId && assignment.SuspendedAt == null &&
                member.RoleId == Permissions.Administrator && user.Status == IdentityStatus.Verified
            select assignment;
        return administrators.AnyAsync(x => x.UserId == userId && companyIds.Contains(x.CompanyId) &&
            !administrators.Any(other => other.CompanyId == x.CompanyId && other.UserId != userId), ct);
    }

    private static IResult LastAdministrator() => ApiSupport.Problem(409, "Assign another active Company Administrator before removing this access.");

    private static async Task<IResult> Invite(Guid subscriberId, InviteRequest input, HttpContext http, EfiscalDbContext db, IIdentityEmail delivery, CancellationToken ct)
    {
        if (await TenantAccess.ResolveAsync(db, http, subscriberId, Permissions.UsersInvite, ct) is null) return TenantAccess.Missing();
        if (!ApiSupport.Email(input.Email)) return ApiSupport.Invalid("email", "Enter a valid email address.");
        if (!delivery.Available) return ApiSupport.Problem(503, "Invitation email delivery is unavailable");
        if (!ValidCompanies(input.CompanyIds)) return ApiSupport.Invalid("companyIds", "Select one or more authorized company files.");
        var companyIds = input.CompanyIds.Distinct().ToArray();
        var actor = http.UserId();
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        var access = await TenantAccess.ResolveAsync(db, http, subscriberId, Permissions.UsersInvite, ct);
        if (access is null) return TenantAccess.Missing();
        if (!await new CreditEngine(db).AllowsOperations(subscriberId, DateTimeOffset.UtcNow, ct))
            return ApiSupport.Problem(409, "The client's account does not allow new invitations");
        if (!Permissions.CanAssign(access.Role, input.RoleId)) return ApiSupport.Problem(403, "This role cannot be assigned");
        if (await TenantAccess.Companies(db, subscriberId, actor, access).CountAsync(x => companyIds.Contains(x.Id), ct) != companyIds.Length)
            return TenantAccess.Missing();
        return await IssueInvitation(access.Subscriber, actor, input.Email, input.RoleId, companyIds, db, delivery, transaction, ct);
    }

    internal static async Task<IResult> CompanyAdministratorInvitations(Guid subscriberId, Guid companyId, HttpContext http,
        EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        if (!await CanOnboardCompany(db, http.UserId(), ct) ||
            !await db.Subscribers.AnyAsync(x => x.Id == subscriberId && x.DevelopmentFixture == env.IsDevelopment(), ct) ||
            !await db.Companies.AnyAsync(x => x.SubscriberId == subscriberId && x.Id == companyId, ct))
            return TenantAccess.Missing();
        var now = DateTimeOffset.UtcNow;
        var invitations = await (from scope in db.InvitationCompanies.AsNoTracking()
            join invite in db.Invitations on new { scope.SubscriberId, Id = scope.InvitationId } equals new { invite.SubscriberId, invite.Id }
            where scope.SubscriberId == subscriberId && scope.CompanyId == companyId && invite.VendorInvitedById != null &&
                (invite.RoleId == Permissions.Administrator || invite.RoleId == Permissions.ClientOperator ||
                 invite.RoleId == Permissions.Auditor || invite.RoleId == Permissions.Owner)
            orderby invite.ExpiresAt descending, invite.Id
            select new { invite.Id, invite.Email, invite.ExpiresAt, invite.RoleId,
                deliveryStatus = db.Set<OnboardingMailJob>().Where(x => x.SubscriberId == subscriberId && x.TargetId == invite.Id)
                    .OrderByDescending(x => x.CreatedAt).Select(x => x.State).FirstOrDefault(),
                status = invite.AcceptedAt != null ? "Accepted" : invite.ExpiresAt > now ? "Pending" : "Expired" }).Take(25).ToArrayAsync(ct);
        return Results.Ok(new { invitations });
    }

    internal static async Task<IResult> InviteCompanyAdministrator(Guid subscriberId, Guid companyId, CompanyAdministratorInvite input,
        HttpContext http, EfiscalDbContext db, IIdentityEmail delivery, OnboardingMail onboardingMail, IWebHostEnvironment env, DevelopmentMailPolicy mail, CancellationToken ct)
    {
        if (!ApiSupport.Email(input.Email)) return ApiSupport.Invalid("email", "Enter a valid email address.");
        if (env.IsDevelopment() && !mail.AcceptsAddress(input.Email))
            return ApiSupport.Invalid("email", "Use a synthetic .test email address.");
        if (input.RoleId is not (Permissions.Administrator or Permissions.ClientOperator or Permissions.Auditor or Permissions.Owner))
            return ApiSupport.Invalid("roleId", "Choose an eligible client role.");
        if (!delivery.Available && !onboardingMail.Enabled) return ApiSupport.Problem(503, "Invitation email delivery is unavailable");
        var actor = http.UserId();
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        if (!await CanOnboardCompany(db, actor, ct)) return TenantAccess.Missing();
        var subscriber = await db.Subscribers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == subscriberId &&
            x.Status == CommercialStatus.Active && x.DevelopmentFixture == env.IsDevelopment(), ct);
        if (subscriber is null || !await db.Companies.AnyAsync(x => x.SubscriberId == subscriberId && x.Id == companyId && x.ArchivedAt == null, ct))
            return TenantAccess.Missing();
        if (input.RoleId == Permissions.Owner)
        {
            if (subscriber.Billing != ConnectionRequests.Manual)
                return ApiSupport.Invalid("roleId", "Choose a company administrator, client operator or auditor.");
            if (!await CanInviteManualOwner(subscriber, input.Email, db, ct)) return TenantAccess.Missing();
        }
        else if (subscriber.Billing == ConnectionRequests.Manual &&
            !await db.SubscriberMemberships.AnyAsync(x => x.SubscriberId == subscriberId && x.RoleId == Permissions.Owner, ct))
            return ApiSupport.Problem(409, "Complete account owner activation before inviting additional users.");
        if (!await new CreditEngine(db).AllowsOperations(subscriberId, DateTimeOffset.UtcNow, ct))
            return ApiSupport.Problem(409, "The subscription does not allow new invitations");
        return await IssueInvitation(subscriber, actor, input.Email, input.RoleId, [companyId], db, delivery, transaction, ct,
            vendor: true, reissue: input.Reissue && input.RoleId == Permissions.Owner, onboardingMail: onboardingMail);
    }

    private static Task<bool> OnboardingCompany(EfiscalDbContext db, Guid subscriber, Guid company, bool development, CancellationToken ct) =>
        db.Companies.AnyAsync(x => x.SubscriberId == subscriber && x.Id == company &&
            x.ArchivedAt == null &&
            db.Subscribers.Any(s => s.Id == subscriber && s.DevelopmentFixture == development), ct);

    private static async Task<bool> CanInviteManualOwner(Subscriber subscriber, string email, EfiscalDbContext db, CancellationToken ct)
    {
        if (subscriber.Billing != ConnectionRequests.Manual) return false;
        var contact = await db.Set<ConnectionRequest>().Where(x => x.SubscriberId == subscriber.Id && x.EmailConfirmedAt != null && x.ArchivedAt == null)
            .Select(x => x.Email).SingleOrDefaultAsync(ct);
        return string.Equals(contact, email.Trim(), StringComparison.OrdinalIgnoreCase) &&
            !await db.SubscriberMemberships.AnyAsync(x => x.SubscriberId == subscriber.Id && x.RoleId == Permissions.Owner, ct);
    }

    internal static async Task<IResult> CompanyOperators(Guid subscriberId, Guid companyId, string? q, HttpContext http,
        EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        if (!await CanOnboardCompany(db, http.UserId(), ct) || !await OnboardingCompany(db, subscriberId, companyId, env.IsDevelopment(), ct))
            return TenantAccess.Missing();
        if (!ApiSupport.Optional(q, 100)) return ApiSupport.Invalid("q", "Use a shorter name or email.");
        var search = (q ?? "").Trim().ToUpperInvariant();
        var members = await (from member in db.SubscriberMemberships.AsNoTracking()
                             join user in db.Users on member.UserId equals user.Id
                             join identity in db.UserIdentities on user.Id equals identity.UserId
                             where member.SubscriberId == subscriberId && user.Kind == IdentityKind.Customer &&
                                 user.Status == IdentityStatus.Verified && member.RoleId == Permissions.ClientOperator &&
                                 (search == "" || identity.NormalizedEmail.Contains(search) || user.FullName.ToUpper().Contains(search))
                             orderby user.FullName, user.Id
                             select new
                             {
                                 user.Id, user.FullName, identity.Email,
                                 assigned = db.CompanyMemberships.Any(x => x.SubscriberId == subscriberId && x.CompanyId == companyId &&
                                     x.UserId == user.Id && x.SuspendedAt == null)
                             }).Take(50).ToArrayAsync(ct);
        var company = await db.Companies.AsNoTracking().Where(x => x.SubscriberId == subscriberId && x.Id == companyId)
            .Select(x => new { x.Id, x.Code, x.RegisteredName }).SingleAsync(ct);
        return Results.Ok(new { company, members });
    }

    internal static async Task<IResult> SetCompanyOperator(Guid subscriberId, Guid companyId, Guid operatorId, CompanyAccessStatus input,
        HttpContext http, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        if (input.Suspended is null) return ApiSupport.Invalid("suspended", "Choose whether to grant or suspend company access.");
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        if (!await CanOnboardCompany(db, http.UserId(), ct) || !await OnboardingCompany(db, subscriberId, companyId, env.IsDevelopment(), ct) ||
            !await db.SubscriberMemberships.AnyAsync(x => x.SubscriberId == subscriberId && x.UserId == operatorId &&
                x.RoleId == Permissions.ClientOperator && db.Users.Any(u => u.Id == x.UserId && u.Kind == IdentityKind.Customer &&
                    u.Status == IdentityStatus.Verified), ct))
            return TenantAccess.Missing();
        var scope = await db.CompanyMemberships.SingleOrDefaultAsync(x => x.SubscriberId == subscriberId && x.CompanyId == companyId && x.UserId == operatorId, ct);
        if (input.Suspended.Value == (scope is null || scope.SuspendedAt.HasValue)) return Results.NoContent();
        if (!input.Suspended.Value && !await new CreditEngine(db).AllowsOperations(subscriberId, DateTimeOffset.UtcNow, ct))
            return ApiSupport.Problem(409, "The subscription does not allow new company access");
        if (scope is null)
            db.CompanyMemberships.Add(new CompanyMembership { SubscriberId = subscriberId, CompanyId = companyId, UserId = operatorId });
        else
            scope.SuspendedAt = input.Suspended.Value ? DateTimeOffset.UtcNow : null;
        if (input.Suspended.Value) await ClearCompanyContext(db, subscriberId, companyId, operatorId, ct);
        db.Audit(input.Suspended.Value ? "CompanyOperator.Suspended" : "CompanyOperator.Granted", http.UserId(), subscriberId, operatorId, companyId);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    internal sealed record CompanyUserUpdate(string? RoleId, bool? Suspended);
    internal sealed record CompanyUserProfile(string? FullName, string? Mobile);

    internal static async Task<IResult> CompanyUsers(Guid subscriberId, Guid companyId, string? q, int? page, HttpContext http,
        EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        if (!await CanOnboardCompany(db, http.UserId(), ct) || !await OnboardingCompany(db, subscriberId, companyId, env.IsDevelopment(), ct))
            return TenantAccess.Missing();
        if (!ApiSupport.Optional(q, 100)) return ApiSupport.Invalid("q", "Use a shorter name or email.");
        var search = (q ?? "").Trim().ToUpperInvariant();
        var number = Math.Clamp(page ?? 1, 1, 10000);
        const int pageSize = 25;
        var assignments = db.CompanyMemberships.AsNoTracking();
        var members = await (from member in db.SubscriberMemberships.AsNoTracking()
                             join user in db.Users on member.UserId equals user.Id
                             join identity in db.UserIdentities on user.Id equals identity.UserId
                             join assignment in assignments.Where(x => x.SubscriberId == subscriberId && x.CompanyId == companyId)
                                 on user.Id equals assignment.UserId into companyAssignments
                             from assignment in companyAssignments.DefaultIfEmpty()
                             where member.SubscriberId == subscriberId && user.Kind == IdentityKind.Customer &&
                                 (assignment != null || member.RoleId == Permissions.Owner ||
                                  (user.Status == IdentityStatus.Verified &&
                                   (member.RoleId == Permissions.Administrator || member.RoleId == Permissions.ClientOperator))) &&
                                 (search == "" || identity.NormalizedEmail.Contains(search) || user.FullName.ToUpper().Contains(search))
                             orderby user.FullName, user.Id
                             select new
                             {
                                 user.Id, user.FullName, user.Mobile, identity.Email, member.RoleId, user.Status,
                                 assigned = assignment != null || member.RoleId == Permissions.Owner,
                                 suspended = assignment != null && assignment.SuspendedAt != null,
                                 roleEditable = !assignments.Any(x => x.SubscriberId == subscriberId && x.UserId == user.Id && x.CompanyId != companyId),
                                 profileEditable = assignment != null && user.Status == IdentityStatus.Verified &&
                                    (member.RoleId == Permissions.Administrator || member.RoleId == Permissions.ClientOperator) &&
                                    !db.SubscriberMemberships.Any(x => x.UserId == user.Id && x.SubscriberId != subscriberId)
                             }).Skip((number - 1) * pageSize).Take(pageSize + 1).ToArrayAsync(ct);
        var company = await db.Companies.AsNoTracking().Where(x => x.SubscriberId == subscriberId && x.Id == companyId)
            .Select(x => new { x.Id, x.Code, x.RegisteredName }).SingleAsync(ct);
        return Results.Ok(new
        {
            company, hasMore = members.Length > pageSize,
            members = members.Take(pageSize).Select(x => new
                { x.Id, x.FullName, x.Mobile, x.Email, x.RoleId, identityStatus = x.Status.ToString(), x.assigned, x.suspended, x.roleEditable, x.profileEditable })
        });
    }

    internal static async Task<IResult> SaveCompanyUserProfile(Guid subscriberId, Guid companyId, Guid userId, CompanyUserProfile input,
        HttpContext http, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        if (!ApiSupport.Text(input.FullName, 100) || !IdentityEndpoints.PhoneValid(input.Mobile))
            return ApiSupport.Invalid("profile", "Enter a full name and a Philippine mobile number.");
        var actor = http.UserId();
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        if (!await CanOnboardCompany(db, actor, ct) || !await OnboardingCompany(db, subscriberId, companyId, env.IsDevelopment(), ct) ||
            !await db.CompanyMemberships.AnyAsync(x => x.SubscriberId == subscriberId && x.CompanyId == companyId && x.UserId == userId, ct))
            return TenantAccess.Missing();
        var identity = await IdentitySecurity.LockAsync(db, userId, ct);
        var member = await db.SubscriberMemberships.FindAsync([subscriberId, userId], ct);
        if (identity is null || identity.User.Kind != IdentityKind.Customer || identity.User.Status != IdentityStatus.Verified ||
            member?.RoleId is not (Permissions.Administrator or Permissions.ClientOperator) ||
            await db.SubscriberMemberships.AnyAsync(x => x.UserId == userId && x.SubscriberId != subscriberId, ct))
            return TenantAccess.Missing();
        var name = input.FullName!.Trim();
        var mobile = input.Mobile!.Trim();
        if (identity.User.FullName != name || identity.User.Mobile != mobile)
        {
            identity.User.FullName = name;
            identity.User.Mobile = mobile;
            db.Audit("CompanyUser.ProfileUpdated", actor, subscriberId, userId, companyId);
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }
    internal static Task<IResult> SaveCompanyUser(Guid subscriberId, Guid companyId, Guid userId, CompanyUserUpdate input,
        HttpContext http, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct) =>
        ChangeCompanyUser(subscriberId, companyId, userId, input, http, db, env, ct);

    internal static Task<IResult> RemoveCompanyUser(Guid subscriberId, Guid companyId, Guid userId,
        HttpContext http, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct) =>
        ChangeCompanyUser(subscriberId, companyId, userId, null, http, db, env, ct);

    private static async Task<IResult> ChangeCompanyUser(Guid subscriberId, Guid companyId, Guid userId, CompanyUserUpdate? input,
        HttpContext http, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        var actor = http.UserId();
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        if (!await CanOnboardCompany(db, actor, ct) || !await OnboardingCompany(db, subscriberId, companyId, env.IsDevelopment(), ct))
            return TenantAccess.Missing();
        var member = await db.SubscriberMemberships.FindAsync([subscriberId, userId], ct);
        if (member is null || !await db.Users.AnyAsync(x => x.Id == userId && x.Kind == IdentityKind.Customer, ct))
            return TenantAccess.Missing();
        if (member.RoleId == Permissions.Owner) return ApiSupport.Problem(409, "Owner changes require a secure transfer.");
        var assignment = await db.CompanyMemberships.FindAsync([subscriberId, companyId, userId], ct);
        var otherCompanies = await db.CompanyMemberships.AnyAsync(x => x.SubscriberId == subscriberId && x.UserId == userId &&
            x.CompanyId != companyId, ct);
        if (input is null)
        {
            if (assignment is null) return TenantAccess.Missing();
            if (member.RoleId == Permissions.Administrator && await LosesLastAdministrator(db, subscriberId, userId, [companyId], ct))
                return LastAdministrator();
            db.CompanyMemberships.Remove(assignment);
            await ClearCompanyContext(db, subscriberId, companyId, userId, ct);
            db.Audit("CompanyUser.Removed", actor, subscriberId, userId, companyId);
        }
        else
        {
            if (input.RoleId is not (Permissions.Administrator or Permissions.ClientOperator) || input.Suspended is not bool suspended)
                return ApiSupport.Invalid("roleId", "Choose a client role and access status.");
            if (member.RoleId is not (Permissions.Administrator or Permissions.ClientOperator))
                return ApiSupport.Problem(409, "This account role cannot be edited from a company file.");
            var roleChanged = member.RoleId != input.RoleId;
            if (roleChanged && otherCompanies) return ApiSupport.Problem(409, "This user's role also applies to other company files.");
            if (assignment is null && suspended) return ApiSupport.Invalid("suspended", "Grant access before suspending a user.");
            if (assignment is not null && !roleChanged && suspended == assignment.SuspendedAt.HasValue) return Results.NoContent();
            if ((!suspended || roleChanged) &&
                (!await db.Users.AnyAsync(x => x.Id == userId && x.Status == IdentityStatus.Verified, ct) ||
                 !await new CreditEngine(db).AllowsOperations(subscriberId, DateTimeOffset.UtcNow, ct)))
                return ApiSupport.Problem(409, "The client account and user must be active to grant or change access.");
            if (member.RoleId == Permissions.Administrator && (suspended || roleChanged) &&
                await LosesLastAdministrator(db, subscriberId, userId, [companyId], ct)) return LastAdministrator();
            if (assignment is null)
            {
                assignment = new CompanyMembership { SubscriberId = subscriberId, CompanyId = companyId, UserId = userId };
                db.CompanyMemberships.Add(assignment);
            }
            if (roleChanged)
            {
                member.RoleId = input.RoleId;
                db.Audit(input.RoleId == Permissions.Administrator ? "CompanyUser.RoleSetToAdministrator" : "CompanyUser.RoleSetToOperator",
                    actor, subscriberId, userId, companyId);
            }
            if (suspended != assignment.SuspendedAt.HasValue || db.Entry(assignment).State == EntityState.Added)
                db.Audit(suspended ? "CompanyUser.Suspended" : "CompanyUser.Granted", actor, subscriberId, userId, companyId);
            assignment.SuspendedAt = suspended ? assignment.SuspendedAt ?? DateTimeOffset.UtcNow : null;
            if (suspended) await ClearCompanyContext(db, subscriberId, companyId, userId, ct);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static Task<int> ClearCompanyContext(EfiscalDbContext db, Guid subscriberId, Guid companyId, Guid userId, CancellationToken ct) =>
        db.Sessions.Where(x => x.UserId == userId && x.ActiveSubscriberId == subscriberId && x.ActiveCompanyId == companyId)
            .ExecuteUpdateAsync(sessions => sessions.SetProperty(x => x.ActiveCompanyId, (Guid?)null)
                .SetProperty(x => x.ActiveBranchId, (Guid?)null).SetProperty(x => x.ActiveSubscriberId, (Guid?)null), ct);

    internal static async Task<IResult> CancelCompanyInvitation(Guid subscriberId, Guid companyId, Guid invitationId,
        HttpContext http, EfiscalDbContext db, IWebHostEnvironment env, OnboardingMail onboardingMail, CancellationToken ct)
    {
        var actor = http.UserId();
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        if (!await CanOnboardCompany(db, actor, ct) || !await OnboardingCompany(db, subscriberId, companyId, env.IsDevelopment(), ct))
            return TenantAccess.Missing();
        var invitation = await db.Invitations.SingleOrDefaultAsync(x => x.SubscriberId == subscriberId && x.Id == invitationId &&
            x.VendorInvitedById != null && x.RoleId != Permissions.Owner &&
            db.InvitationCompanies.Any(scope => scope.SubscriberId == subscriberId && scope.InvitationId == invitationId && scope.CompanyId == companyId) &&
            !db.InvitationCompanies.Any(scope => scope.SubscriberId == subscriberId && scope.InvitationId == invitationId && scope.CompanyId != companyId), ct);
        if (invitation is null) return TenantAccess.Missing();
        if (invitation.AcceptedAt is not null) return ApiSupport.Problem(409, "This invitation was already accepted. Manage the user's company access.");
        var now = DateTimeOffset.UtcNow;
        if (invitation.ExpiresAt <= now) return Results.NoContent();
        invitation.ExpiresAt = now;
        await onboardingMail.CancelQueued(subscriberId, invitationId, ct);
        db.Audit("CompanyUser.InvitationCancelled", actor, subscriberId, invitationId, companyId);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static Task<bool> CanOnboardCompany(EfiscalDbContext db, Guid actor, CancellationToken ct) =>
        db.VendorConnectorGrants.AnyAsync(x => x.UserId == actor && x.Permission == TenantEndpoints.OnboardClients &&
            db.Users.Any(user => user.Id == actor && user.Kind == IdentityKind.Vendor && user.Status == IdentityStatus.Verified), ct);

    private static async Task<IResult> IssueInvitation(Subscriber subscriber, Guid actor, string email, string role, Guid[] companyIds,
        EfiscalDbContext db, IIdentityEmail delivery, IDbContextTransaction transaction, CancellationToken ct, bool vendor = false,
        bool reissue = false, OnboardingMail? onboardingMail = null)
    {
        var subscriberId = subscriber.Id;
        var normalized = ApiSupport.NormalizeEmail(email);
        var now = DateTimeOffset.UtcNow;
        var pending = await db.Invitations.SingleOrDefaultAsync(x => x.SubscriberId == subscriberId && x.NormalizedEmail == normalized && x.AcceptedAt == null && x.ExpiresAt > now, ct);
        if (pending is not null)
        {
            if (!reissue || pending.RoleId != Permissions.Owner) return ApiSupport.Problem(409, "An active invitation already exists");
            if (pending.ActivationDigest is not null && pending.ExpiresAt > now.AddDays(2).AddMinutes(-1))
                return ApiSupport.Problem(409, "Wait one minute before replacing an active invitation.");
            pending.ExpiresAt = now;
            pending.ActivationDigest = null;
            if (onboardingMail is { Enabled: true }) await onboardingMail.CancelQueued(subscriberId, pending.Id, ct);
            db.Audit("InvitationReplaced", actor, subscriberId, pending.Id);
        }
        var exists = await (from m in db.SubscriberMemberships
                    join i in db.UserIdentities on m.UserId equals i.UserId
                    where m.SubscriberId == subscriberId && i.NormalizedEmail == normalized
                    select m.UserId).AnyAsync(ct);
        if (exists) return ApiSupport.Problem(409, "This address already belongs to a subscriber member");
        var occupied = await db.SubscriberMemberships.CountAsync(x => x.SubscriberId == subscriberId, ct);
        var reserved = await db.Invitations.CountAsync(x => x.SubscriberId == subscriberId && x.AcceptedAt == null && x.ExpiresAt > now, ct);
        if (occupied + reserved - (pending is null ? 0 : 1) >= subscriber.UserLimit)
            return ApiSupport.Problem(409, "Subscriber user allowance reached");
        var token = IdentitySecurity.Token();
        var activation = role == Permissions.Owner ? Convert.ToHexString(RandomNumberGenerator.GetBytes(8)) : null;
        var invitation = new Invitation { SubscriberId = subscriberId, InvitedById = vendor ? null : actor,
            VendorInvitedById = vendor ? actor : null, Email = email.Trim(),
            NormalizedEmail = normalized, RoleId = role, Digest = IdentitySecurity.Digest(token), ExpiresAt = now.AddDays(2),
            ActivationDigest = activation is null ? null : IdentitySecurity.Digest(activation) };
        db.Invitations.Add(invitation);
        db.InvitationCompanies.AddRange(companyIds.Select(company => new InvitationCompany { SubscriberId = subscriberId, InvitationId = invitation.Id, CompanyId = company }));
        db.Audit(vendor ? "CompanyUser.Invited" : "InvitationCreated", actor, subscriberId, invitation.Id,
            companyIds.Length == 1 ? companyIds[0] : null);
        var invitationPath = activation is null ? "/invitation" : "/invitation?setup=owner";
        var body = activation is null ? null :
            $"Open the private link to activate your eFiscal account. Your company activation code is: {activation}. The link and code expire in 48 hours.";
        if (onboardingMail is { Enabled: true })
            onboardingMail.Queue(subscriberId, invitation.Id, invitation.ExpiresAt, invitation.Email, "Your eFiscal invitation", invitationPath, token, body);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (onboardingMail is not { Enabled: true })
            await delivery.SendAsync(invitation.Email, "Your eFiscal invitation", invitationPath, token, ct, body);
        return Results.Accepted(value: new { invitation.Id, invitation.ExpiresAt });
    }

    private static async Task<IResult> Accept(string token, string? activationCode, InvitationRegistration? registration, HttpContext http,
        EfiscalDbContext db, IPasswordHasher<User> hasher, CancellationToken ct)
    {
        if (!IdentitySecurity.ValidToken(token)) return InvalidLink();
        if (registration is not null)
        {
            if (http.User.Identity?.IsAuthenticated == true) return ApiSupport.Problem(409, "Sign out or accept with the invited account.");
            if (!ApiSupport.Text(registration.FullName, 100)) return ApiSupport.Invalid("fullName", "Enter your full name.");
            if (!IdentityEndpoints.PhoneValid(registration.Mobile)) return ApiSupport.Invalid("mobile", "Enter a Philippine mobile number.");
            if (!IdentitySecurity.ValidPassword(registration.Password) || registration.Password != registration.Confirmation)
                return ApiSupport.Invalid("password", "Use a matching password of 12 to 128 characters.");
            if (!registration.TermsAccepted || !registration.PrivacyAccepted) return ApiSupport.Invalid("termsAccepted", "Acknowledge both terms and privacy.");
        }
        var digest = IdentitySecurity.Digest(token);
        var tenant = await db.Invitations.Where(x => x.Digest == digest).Select(x => (Guid?)x.SubscriberId).SingleOrDefaultAsync(ct);
        if (tenant is not Guid subscriberId) return InvalidLink();

        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        var invite = await db.Invitations.SingleOrDefaultAsync(x => x.SubscriberId == subscriberId && x.Digest == digest, ct);
        var subscriber = await db.Subscribers.FindAsync([subscriberId], ct);
        var development = http.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
        var now = DateTimeOffset.UtcNow;
        if (invite is null || invite.AcceptedAt is not null || invite.ExpiresAt <= now || subscriber?.Status != CommercialStatus.Active ||
            (!development && subscriber.DevelopmentFixture)) return InvalidLink();
        if (!await new CreditEngine(db).AllowsOperations(subscriberId, now, ct))
            return ApiSupport.Problem(409, "The client's account does not allow invitation acceptance");

        var actorRole = await (from m in db.SubscriberMemberships
                        join u in db.Users on m.UserId equals u.Id
                        where m.SubscriberId == subscriberId && m.UserId == invite.InvitedById && u.Status == IdentityStatus.Verified
                        select m.RoleId).SingleOrDefaultAsync(ct);
        var companies = await db.InvitationCompanies.Where(x => x.SubscriberId == subscriberId && x.InvitationId == invite.Id)
            .Select(x => x.CompanyId).ToArrayAsync(ct);
        var vendorInvitation = invite.VendorInvitedById is Guid vendor && companies.Length == 1 &&
            (invite.RoleId is Permissions.Administrator or Permissions.ClientOperator or Permissions.Auditor ||
                (invite.RoleId == Permissions.Owner && await CanInviteManualOwner(subscriber, invite.Email, db, ct))) &&
            development == subscriber.DevelopmentFixture && await CanOnboardCompany(db, vendor, ct);
        if (subscriber.Billing == ConnectionRequests.Manual && !vendorInvitation) return InvalidLink();
        if (!vendorInvitation && (actorRole is null || !Permissions.CanAssign(actorRole, invite.RoleId) ||
            !await db.RolePermissions.AnyAsync(x => x.RoleId == actorRole && x.PermissionId == Permissions.UsersInvite, ct))) return InvalidLink();
        if (companies.Length == 0 || (!vendorInvitation && actorRole != Permissions.Owner &&
            await db.CompanyMemberships.CountAsync(x => x.SubscriberId == subscriberId && x.UserId == invite.InvitedById &&
                x.SuspendedAt == null && companies.Contains(x.CompanyId), ct) != companies.Length))
            return InvalidLink();
        if (await db.SubscriberMemberships.CountAsync(x => x.SubscriberId == subscriberId, ct) >= subscriber.UserLimit)
            return ApiSupport.Problem(409, "Subscriber user allowance reached");

        var ownerActivation = invite.RoleId == Permissions.Owner;
        if (ownerActivation)
        {
            var code = activationCode?.Trim().ToUpperInvariant();
            if (invite.ActivationDigest is null || invite.ActivationFailures >= 5) return InvalidLink();
            if (code is not { Length: 16 } || !code.All(char.IsAsciiHexDigit) ||
                !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(invite.ActivationDigest), Convert.FromHexString(IdentitySecurity.Digest(code))))
            {
                invite.ActivationFailures++;
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return ApiSupport.Invalid("activationCode", "Enter the company activation code from your email.");
            }
            if (registration is not null)
            {
                if (!ApiSupport.Email(registration.Username) || ApiSupport.NormalizeEmail(registration.Username!) != invite.NormalizedEmail)
                    return ApiSupport.Invalid("username", "Enter the email address that received the invitation.");
                if (!ApiSupport.Optional(registration.JobTitle, 100) || !ApiSupport.Optional(registration.OfficePhone, 30))
                    return ApiSupport.Invalid("contact", "Use a job title up to 100 characters and an office phone up to 30 characters.");
            }
        }

        Guid userId;
        if (registration is null)
        {
            userId = http.UserId();
            if (!await db.UserIdentities.AnyAsync(x => x.UserId == userId && x.NormalizedEmail == invite.NormalizedEmail, ct)) return InvalidLink();
        }
        else
        {
            if (await db.UserIdentities.AnyAsync(x => x.NormalizedEmail == invite.NormalizedEmail, ct))
                return ApiSupport.Problem(409, "Use the existing sign-in or password recovery to accept this invitation.");
            var user = IdentitySecurity.CreateUser(hasher, invite.Email, registration.FullName, registration.Mobile, registration.Password, verified: true);
            user.DevelopmentFixture = subscriber.DevelopmentFixture;
            userId = user.Id;
            db.Users.Add(user);
            db.Audit("InvitationTermsAndPrivacyAccepted", userId, subscriberId, invite.Id);
        }
        if (await db.SubscriberMemberships.AnyAsync(x => x.SubscriberId == subscriberId && x.UserId == userId, ct)) return InvalidLink();
        invite.AcceptedAt = now;
        invite.ActivationDigest = null;
        db.SubscriberMemberships.Add(new SubscriberMembership { SubscriberId = subscriberId, UserId = userId, RoleId = invite.RoleId, CreatedAt = now,
            JobTitle = ownerActivation ? registration?.JobTitle?.Trim() : null, OfficePhone = ownerActivation ? registration?.OfficePhone?.Trim() : null });
        db.CompanyMemberships.AddRange(companies.Select(company => new CompanyMembership { SubscriberId = subscriberId, CompanyId = company, UserId = userId }));
        db.Audit(vendorInvitation ? "CompanyUser.InvitationAccepted" : "InvitationAccepted", userId, subscriberId, invite.Id,
            companies.Length == 1 ? companies[0] : null);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException error) when (ApiSupport.IsUniqueViolation(error)) { return ApiSupport.Problem(409, "Sign in with the invited account and try again."); }
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Assign(Guid subscriberId, Guid userId, RoleRequest input, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (await TenantAccess.ResolveAsync(db, http, subscriberId, Permissions.UsersManage, ct) is null) return TenantAccess.Missing();
        if (!ValidCompanies(input.CompanyIds)) return ApiSupport.Invalid("companyIds", "Select one or more company files.");
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        var access = await TenantAccess.ResolveAsync(db, http, subscriberId, Permissions.UsersManage, ct);
        if (access is not { IsOwner: true }) return ApiSupport.Problem(403, "This role cannot be assigned");
        return await AssignLocked(subscriberId, userId, input, http.UserId(), "MembershipAssigned", db, ct);
    }

    // Authorization and the subscriber lock must be acquired before calling this method.
    private static async Task<IResult> AssignLocked(Guid subscriberId, Guid userId, RoleRequest input, Guid actor,
        string auditAction, EfiscalDbContext db, CancellationToken ct)
    {
        if (!Permissions.CanAssign(Permissions.Owner, input.RoleId)) return ApiSupport.Problem(403, "This role cannot be assigned");
        if (!ValidCompanies(input.CompanyIds)) return ApiSupport.Invalid("companyIds", "Select one or more company files.");
        var companies = input.CompanyIds.Distinct().ToArray();
        var membership = await db.SubscriberMemberships.FindAsync([subscriberId, userId], ct);
        if (membership is null) return TenantAccess.Missing();
        if (membership.RoleId == Permissions.Owner) return ApiSupport.Problem(409, "Owner changes require a secure transfer");
        if (await db.Companies.CountAsync(x => x.SubscriberId == subscriberId && companies.Contains(x.Id), ct) != companies.Length)
            return TenantAccess.Missing();
        var assignments = await db.CompanyMemberships.Where(x => x.SubscriberId == subscriberId && x.UserId == userId).ToListAsync(ct);
        var removed = assignments.Where(x => !companies.Contains(x.CompanyId)).ToArray();
        var losingAdministrator = input.RoleId == Permissions.Administrator ? removed : assignments.ToArray();
        if (membership.RoleId == Permissions.Administrator && losingAdministrator.Length > 0 &&
            await LosesLastAdministrator(db, subscriberId, userId, losingAdministrator.Select(x => x.CompanyId).ToArray(), ct))
            return LastAdministrator();
        db.CompanyMemberships.RemoveRange(removed);
        membership.RoleId = input.RoleId;
        db.CompanyMemberships.AddRange(companies.Except(assignments.Select(x => x.CompanyId))
            .Select(company => new CompanyMembership { SubscriberId = subscriberId, CompanyId = company, UserId = userId }));
        db.Audit(auditAction, actor, subscriberId, userId);
        await db.SaveChangesAsync(ct);
        await db.Database.CurrentTransaction!.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Remove(Guid subscriberId, Guid userId, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (await TenantAccess.ResolveAsync(db, http, subscriberId, Permissions.UsersManage, ct) is null) return TenantAccess.Missing();
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        if (await TenantAccess.ResolveAsync(db, http, subscriberId, Permissions.UsersManage, ct) is not { IsOwner: true }) return TenantAccess.Missing();
        var membership = await db.SubscriberMemberships.FindAsync([subscriberId, userId], ct);
        if (membership is null) return TenantAccess.Missing();
        if (membership.RoleId == Permissions.Owner) return ApiSupport.Problem(409, "Owner changes require a secure transfer");
        if (membership.RoleId == Permissions.Administrator)
        {
            var companies = await db.CompanyMemberships.Where(x => x.SubscriberId == subscriberId && x.UserId == userId && x.SuspendedAt == null)
                .Select(x => x.CompanyId).ToArrayAsync(ct);
            if (companies.Length > 0 && await LosesLastAdministrator(db, subscriberId, userId, companies, ct)) return LastAdministrator();
        }
        db.Remove(membership);
        db.Audit("MembershipRemoved", http.UserId(), subscriberId, userId);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static bool ValidCompanies(Guid[]? values) => values is { Length: > 0 and <= 100 };
    private static IResult InvalidLink() => ApiSupport.Problem(400, "This invitation is invalid, expired, or unavailable");
}
