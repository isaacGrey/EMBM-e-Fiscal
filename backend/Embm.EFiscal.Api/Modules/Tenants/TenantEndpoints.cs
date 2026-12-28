using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Billing;
using Embm.EFiscal.Api.Modules.CompanyConfiguration;
using Embm.EFiscal.Api.Modules.Identity;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Tenants;

public sealed record CompanyInput(string Code, string RegisteredName, string? TradeName, string BusinessClassification,
    string Address, string Email, string Phone);
public sealed record TaxpayerInput(string Tin, string VatStatus, string RdoCode, DateOnly EffectiveFrom,
    string? RegistrationDetails, string? PermitReference);
public sealed record BranchInput(string Type, string Code, string Name, string Address, string? TaxRegistration, string? RdoCode, string? Contact, bool? RequireClass = null);
public sealed record FirstDocumentSeries(string Type, string Prefix, int Digits, long InitialNumber, DateOnly EffectiveFrom);
public sealed record CreateCompanyRequest(CompanyInput Company, TaxpayerInput Taxpayer, BranchInput Branch,
    string? Logo = null, FirstDocumentSeries[]? Numbering = null, Guid? OperationId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] InvoicePermitInput? InvoicePermit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HasBranches = null);
public sealed record CompanyBrandingInput(string? Logo);
public sealed record ContextRequest(Guid CompanyId, Guid? BranchId);
public sealed record SubscriberInput(string Name);

public static partial class TenantEndpoints
{
    internal const string OnboardClients = "Companies.OnboardClients";

    public static void MapTenants(this WebApplication app)
    {
        var workspace = app.MapGroup("/api/workspace").RequireAuthorization("customer").WithTags("Company workspace");
        workspace.AddEndpointFilter(ApiSupport.Protect);
        workspace.MapGet("/", Workspace);
        var account = workspace.MapGroup("/{subscriberId:guid}");
        account.MapGet("/", SubscriberInformation);
        account.MapPut("/", UpdateSubscriber);
        account.MapGet("/companies", Companies);
        account.MapGet("/rdos", References);
        account.MapGet("/credits", WorkspaceCredits);
        account.MapPost("/context", SetContext);
        var company = account.MapGroup("/companies/{companyId:guid}");
        company.MapGet("/", Details);
        company.MapPut("/", TenantAccess.Missing);
        company.MapPut("/branding", TenantAccess.Missing);
        company.MapPut("/taxpayer", TenantAccess.Missing);
        company.MapGet("/branches", Branches);
        company.MapGet("/branches/{branchId:guid}", GetBranch);
        company.MapPost("/branches", TenantAccess.Missing);
        company.MapPut("/branches/{branchId:guid}", TenantAccess.Missing);
        company.MapPost("/evidence", UploadEvidence).DisableAntiforgery(); // The group enforces the SPA antiforgery header.

        var onboarding = app.MapGroup("/api/vendor/onboarding").RequireAuthorization("vendor").WithTags("Company onboarding");
        onboarding.AddEndpointFilter(ApiSupport.Protect);
        onboarding.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var db = http.RequestServices.GetRequiredService<EfiscalDbContext>();
            http.Response.Headers.CacheControl = "private, no-store";
            return await db.VendorConnectorGrants.AnyAsync(x => x.UserId == http.UserId() && x.Permission == OnboardClients, http.RequestAborted)
                ? await next(context) : ApiSupport.Problem(403, "Company onboarding permission is required.");
        });
        onboarding.MapPost("/lookup", FindOnboardingSubscribers);
        onboarding.MapGet("/requests/{id:guid}/setup", ConnectionRequests.Setup);
        ConnectionRequests.MapVendor(onboarding);
        Modules.Connect.IntegrationRequests.MapVendor(onboarding);
        InvoicePermits.Map(onboarding);
        Modules.Documents.DocumentEndpoints.MapVendorNumbering(onboarding);
        onboarding.MapPost("/{subscriberId:guid}/companies", CreateCompany);
        var setup = onboarding.MapGroup("/{subscriberId:guid}/companies/{companyId:guid}");
        setup.MapGet("/setup", VendorSetupDetails);
        setup.MapPut("/", UpdateCompany);
        setup.MapDelete("/", (Guid subscriberId, Guid companyId, HttpContext http, EfiscalDbContext db, CancellationToken ct) =>
            SetCompanyArchived(subscriberId, companyId, true, http, db, ct));
        setup.MapPost("/restore", (Guid subscriberId, Guid companyId, HttpContext http, EfiscalDbContext db, CancellationToken ct) =>
            SetCompanyArchived(subscriberId, companyId, false, http, db, ct));
        setup.MapPut("/branding", UpdateBranding);
        setup.MapPut("/taxpayer", UpdateTaxpayer);
        setup.MapPost("/branches", (Guid subscriberId, Guid companyId, BranchInput input, HttpContext http, EfiscalDbContext db, CancellationToken ct) =>
            SaveBranch(subscriberId, companyId, null, input, http, db, ct));
        setup.MapPut("/branches/{branchId:guid}", (Guid subscriberId, Guid companyId, Guid branchId, BranchInput input, HttpContext http, EfiscalDbContext db, CancellationToken ct) =>
            SaveBranch(subscriberId, companyId, branchId, input, http, db, ct));
        Modules.MasterData.MasterEndpoints.MapVendorImport(onboarding);
        onboarding.MapGet("/{subscriberId:guid}/companies/{companyId:guid}/invitations", TeamEndpoints.CompanyAdministratorInvitations);
        onboarding.MapPost("/{subscriberId:guid}/companies/{companyId:guid}/invitations", TeamEndpoints.InviteCompanyAdministrator)
            .RequireRateLimiting("identity");
        onboarding.MapGet("/{subscriberId:guid}/companies/{companyId:guid}/operators", TeamEndpoints.CompanyOperators);
        onboarding.MapPut("/{subscriberId:guid}/companies/{companyId:guid}/operators/{operatorId:guid}", TeamEndpoints.SetCompanyOperator);
        onboarding.MapGet("/{subscriberId:guid}/companies/{companyId:guid}/users", TeamEndpoints.CompanyUsers);
        onboarding.MapPut("/{subscriberId:guid}/companies/{companyId:guid}/users/{userId:guid}", TeamEndpoints.SaveCompanyUser);
        onboarding.MapPut("/{subscriberId:guid}/companies/{companyId:guid}/users/{userId:guid}/profile", TeamEndpoints.SaveCompanyUserProfile);
        onboarding.MapDelete("/{subscriberId:guid}/companies/{companyId:guid}/users/{userId:guid}", TeamEndpoints.RemoveCompanyUser);
        onboarding.MapDelete("/{subscriberId:guid}/companies/{companyId:guid}/invitations/{invitationId:guid}", TeamEndpoints.CancelCompanyInvitation);
    }

    private sealed record OwnerLookup(string? Email);

    private static async Task<IResult> FindOnboardingSubscribers(OwnerLookup input, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        if (!ApiSupport.Email(input.Email)) return ApiSupport.Invalid("email", "Enter the account owner's registered email.");
        var normalized = ApiSupport.NormalizeEmail(input.Email!);
        var development = env.IsDevelopment();
        var subscribers = await (from identity in db.UserIdentities
            join membership in db.SubscriberMemberships on identity.UserId equals membership.UserId
            join subscriber in db.Subscribers on membership.SubscriberId equals subscriber.Id
            where identity.NormalizedEmail == normalized && identity.User.Kind == IdentityKind.Customer &&
                identity.User.Status == IdentityStatus.Verified && membership.RoleId == "owner" &&
                subscriber.Status == CommercialStatus.Active && subscriber.DevelopmentFixture == development
            orderby subscriber.Name, subscriber.Id
            select new { subscriber.Id, subscriber.Name, subscriber.CompanyLimit,
                companies = db.Companies.Where(company => company.SubscriberId == subscriber.Id && company.ArchivedAt == null)
                    .OrderBy(company => company.RegisteredName)
                    .Select(company => new { company.Id, company.Code, company.RegisteredName,
                        databaseProvisioned = db.Set<CompanyDatabaseBinding>().Any(binding => binding.SubscriberId == company.SubscriberId && binding.CompanyId == company.Id)
                    }).ToArray() }).Take(50).ToListAsync(ct);
        return Results.Ok(new { subscribers, rdos = await OnboardingRdos(db, development, ct) });
    }

    internal sealed record OnboardingRdo(string Code, string Name, bool DevelopmentFixture);

    internal static Task<OnboardingRdo[]> OnboardingRdos(EfiscalDbContext db, bool development, CancellationToken ct) =>
        db.RdoReferences.AsNoTracking().Where(x => x.Active && (development || !x.DevelopmentFixture))
            .OrderBy(x => x.Code).Select(x => new OnboardingRdo(x.Code, x.Name, x.DevelopmentFixture)).ToArrayAsync(ct);

    internal static Task<Company?> VendorCompany(EfiscalDbContext db, HttpContext http, Guid subscriber, Guid company, CancellationToken ct)
    {
        var actor = http.UserId();
        var fixture = http.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
        return db.Companies.SingleOrDefaultAsync(x => x.SubscriberId == subscriber && x.Id == company &&
            db.Subscribers.Any(s => s.Id == subscriber && s.DevelopmentFixture == fixture) &&
            db.VendorConnectorGrants.Any(g => g.UserId == actor && g.Permission == OnboardClients), ct);
    }

    private static async Task<IResult> VendorSetupDetails(Guid subscriberId, Guid companyId, HttpContext http, EfiscalDbContext db,
        IWebHostEnvironment environment, CancellationToken ct)
    {
        var company = await VendorCompany(db, http, subscriberId, companyId, ct);
        if (company is null) return TenantAccess.Missing();
        var taxpayer = await db.TaxpayerProfiles.AsNoTracking().SingleAsync(x => x.SubscriberId == subscriberId && x.CompanyId == companyId, ct);
        var assignments = await db.RdoAssignments.AsNoTracking().Where(x => x.SubscriberId == subscriberId && x.CompanyId == companyId)
            .OrderByDescending(x => x.EffectiveFrom).ToListAsync(ct);
        return Results.Ok(new
        {
            details = new { company, taxpayer = new { taxpayer.Tin, taxpayer.VatStatus, taxpayer.RegistrationDetails, taxpayer.PermitReference,
                verificationStatus = taxpayer.VerificationStatus.ToString(), issuanceStatus = taxpayer.IssuanceStatus.ToString() },
                configurationStatus = company.ConfigurationStatus.ToString(), assignments, evidence = Array.Empty<object>() },
            branches = await BranchQuery(db, subscriberId, companyId).OrderBy(x => x.Code).ToListAsync(ct),
            rdos = await OnboardingRdos(db, environment.IsDevelopment(), ct),
            databaseProvisioned = await db.Set<CompanyDatabaseBinding>().AnyAsync(x => x.SubscriberId == subscriberId && x.CompanyId == companyId, ct)
        });
    }

    private static async Task<IResult> WorkspaceCredits(Guid subscriberId, HttpContext http, EfiscalDbContext db, CreditEngine engine, CancellationToken ct)
    {
        var grant = await TenantAccess.ResolveAsync(db, http, subscriberId, Permissions.CompanyView, ct, existingRecords: true);
        if (grant is null) return TenantAccess.Missing();
        var wallet = await db.CreditWallets.AsNoTracking().SingleOrDefaultAsync(x => x.SubscriberId == subscriberId, ct);
        var available = wallet is null ? 0 : await engine.Available(wallet.Id, DateTimeOffset.UtcNow, ct);
        return Results.Ok(new { available });
    }

    private static async Task<IResult> Workspace(HttpContext http, EfiscalDbContext db, IWebHostEnvironment environment, CancellationToken ct)
    {
        var id = http.UserId();
        var isDevelopment = environment.IsDevelopment();
        var members = await (from m in db.SubscriberMemberships
                       join s in db.Subscribers on m.SubscriberId equals s.Id
                       where m.UserId == id && (isDevelopment || !s.DevelopmentFixture)
                       orderby s.Name
                       select new { s.Id, s.Name, s.PlanId, s.Billing, s.Status, s.CompanyLimit, s.UserLimit, s.DevelopmentFixture, m.RoleId })
            .ToListAsync(ct);
        var subscribers = members.Select(s => new { s.Id, s.Name, s.PlanId, s.Billing, status = s.Status.ToString(),
            s.CompanyLimit, s.UserLimit, s.DevelopmentFixture, s.RoleId });
        var session = await db.Sessions.AsNoTracking().SingleAsync(x => x.Id == http.SessionId(), ct);
        var intent = await db.Registrations.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == id, ct);
        object? active = null;
        if (session.ActiveSubscriberId is Guid subscriber && session.ActiveCompanyId is Guid company &&
            await TenantAccess.CompanyAsync(db, http, subscriber, company, Permissions.CompanyView, ct, existingRecords: true) is not null)
        {
            var branch = session.ActiveBranchId is Guid branchId &&
                await db.Branches.AnyAsync(x => x.Id == branchId && x.SubscriberId == subscriber && x.CompanyId == company, ct) ? session.ActiveBranchId : null;
            active = new { subscriberId = subscriber, companyId = company, branchId = branch };
        }
        if (active is null)
        {
            foreach (var member in members.OrderBy(x => x.Id))
            {
                var grant = await TenantAccess.ResolveAsync(db, http, member.Id, Permissions.CompanyView, ct, existingRecords: true);
                if (grant is null) continue;
                var first = await TenantAccess.Companies(db, member.Id, id, grant).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
                    .Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
                if (first is null) continue;
                active = new { subscriberId = member.Id, companyId = first.Value, branchId = (Guid?)null };
                break;
            }
        }
        return Results.Ok(new { subscribers, active, pending = members.Count == 0 && intent is not null
            ? new { intent.PlanId, intent.Billing, intent.Classification, status = "PendingPayment" } : null });
    }

    private static async Task<IResult> SubscriberInformation(Guid subscriberId, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        var access = await TenantAccess.ResolveAsync(db, http, subscriberId, null, ct);
        if (access is null) return TenantAccess.Missing();
        var account = access.Subscriber;
        return Results.Ok(new { account.Id, account.Name, account.PlanId, account.Billing, status = account.Status.ToString(),
            account.CompanyLimit, account.UserLimit, canManage = access.IsOwner });
    }

    private static async Task<IResult> UpdateSubscriber(Guid subscriberId, SubscriberInput input, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (await TenantAccess.ResolveAsync(db, http, subscriberId, null, ct) is not { IsOwner: true }) return TenantAccess.Missing();
        if (!ApiSupport.Text(input.Name, 150)) return ApiSupport.Invalid("name", "Enter a subscriber name of 1 to 150 characters.");
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        if (await TenantAccess.ResolveAsync(db, http, subscriberId, null, ct) is not { IsOwner: true }) return TenantAccess.Missing();
        var row = (await db.Subscribers.FindAsync([subscriberId], ct))!;
        row.Name = input.Name.Trim();
        db.Audit("SubscriberInformationUpdated", http.UserId(), subscriberId, subscriberId);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Companies(Guid subscriberId, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        var grant = await TenantAccess.ResolveAsync(db, http, subscriberId, Permissions.CompanyView, ct, existingRecords: true);
        if (grant is null) return TenantAccess.Missing();
        var query = TenantAccess.Companies(db, subscriberId, http.UserId(), grant);
        var companies = await query.OrderBy(x => x.RegisteredName)
            .Select(x => new
            {
                x.Id, x.Code, x.RegisteredName,
                HasBranches = x.HasBranches == true || db.Branches.Any(branch =>
                    branch.SubscriberId == x.SubscriberId && branch.CompanyId == x.Id && branch.Type == "Branch")
            }).ToListAsync(ct);
        return Results.Ok(new { companies, permissions = grant.Grants, canAddCompany = false });
    }

    private static async Task<IResult> Details(Guid subscriberId, Guid companyId, HttpContext http, EfiscalDbContext db,
        CompanyRegistrationEvidence registrationEvidence, CancellationToken ct)
    {
        var company = await TenantAccess.CompanyAsync(db, http, subscriberId, companyId, Permissions.CompanyView, ct, existingRecords: true);
        if (company is null) return TenantAccess.Missing();
        var taxpayer = await db.TaxpayerProfiles.AsNoTracking().SingleAsync(x => x.SubscriberId == subscriberId && x.CompanyId == companyId, ct);
        var assignments = await db.RdoAssignments.AsNoTracking().Where(x => x.SubscriberId == subscriberId && x.CompanyId == companyId)
            .OrderByDescending(x => x.EffectiveFrom).ToListAsync(ct);
        var evidence = await registrationEvidence.List(subscriberId, companyId, ct);
        return Results.Ok(new { company, taxpayer = new { taxpayer.Tin, taxpayer.VatStatus, taxpayer.RegistrationDetails, taxpayer.PermitReference,
            verificationStatus = taxpayer.VerificationStatus.ToString(), issuanceStatus = taxpayer.IssuanceStatus.ToString() },
            configurationStatus = company.ConfigurationStatus.ToString(), assignments, evidence });
    }

    private static async Task<IResult> References(Guid subscriberId, HttpContext http, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        if (await TenantAccess.ResolveAsync(db, http, subscriberId, Permissions.CompanyView, ct, existingRecords: true) is null) return TenantAccess.Missing();
        var development = env.IsDevelopment();
        return Results.Ok(await db.RdoReferences.Where(x => x.Active && (development || !x.DevelopmentFixture)).OrderBy(x => x.Code).ToListAsync(ct));
    }

    private static async Task<IResult> SetContext(Guid subscriberId, ContextRequest input, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        if (await TenantAccess.CompanyAsync(db, http, subscriberId, input.CompanyId, Permissions.CompanyView, ct, existingRecords: true) is null ||
            (input.BranchId is Guid branch && !await BranchQuery(db, subscriberId, input.CompanyId).AnyAsync(x => x.Id == branch, ct)))
            return TenantAccess.Missing();
        var session = (await db.Sessions.FindAsync([http.SessionId()], ct))!;
        session.ActiveSubscriberId = subscriberId;
        session.ActiveCompanyId = input.CompanyId;
        session.ActiveBranchId = input.BranchId;
        db.SecurityAudits.Add(new SecurityAudit { Action = "CompanyContextSelected", ActorId = http.UserId(),
            SubscriberId = subscriberId, CompanyId = input.CompanyId, BranchId = input.BranchId, At = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CreateCompany(Guid subscriberId, CreateCompanyRequest input, HttpContext http,
        EfiscalDbContext db, CompanyDatabases storage, CancellationToken ct)
    {
        if (ValidateCompany(input.Company) is { } companyError) return companyError;
        if (ValidateTax(input.Taxpayer) is { } taxError) return taxError;
        if (ValidateBranch(input.Branch) is { } branchError) return branchError;
        if (input.HasBranches == false && input.Branch.Type != "HeadOffice")
            return ApiSupport.Invalid("branch.type", "The location for a single-location company must be a head office.");
        if (!TemplateRules.ValidLogo(input.Logo)) return ApiSupport.Invalid("logo", TemplateRules.LogoSizeMessage);
        var numbering = input.Numbering ?? [];
        if (numbering.Length != 0 && (numbering.Length != 3 || numbering.Any(x => x is null) ||
            !numbering.Select(x => x.Type).ToHashSet().SetEquals(["SalesInvoice", "SalesOrder", "CreditMemo"])))
            return ApiSupport.Invalid("numbering", "Supply one series each for Sales Invoice, Sales Order, and Credit Memo.");
        if (numbering.Any(x => x.Digits < 6))
            return ApiSupport.Invalid("numbering", "Use at least six digits for each initial document series.");
        if (input.InvoicePermit is { } permit)
        {
            if (InvoicePermits.Validate(permit) is { } permitError) return permitError;
            var invoice = numbering.SingleOrDefault(x => x.Type == "SalesInvoice");
            if (permit.ExpectedRevision != 0 || invoice is null ||
                !string.Equals(invoice.Prefix?.Trim(), permit.Prefix?.Trim(), StringComparison.OrdinalIgnoreCase) ||
                invoice.Digits != permit.Digits || invoice.InitialNumber != permit.FirstSerial ||
                invoice.EffectiveFrom < permit.ValidFrom || invoice.EffectiveFrom > permit.ValidThrough)
                return ApiSupport.Invalid("invoicePermit", "Match the initial Sales Invoice sequence to the approved PTI prefix, first serial, and validity dates.");
        }

        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        var subscriber = await db.Subscribers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == subscriberId, ct);
        if (subscriber is null || subscriber.DevelopmentFixture != http.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment())
            return TenantAccess.Missing();
        if (subscriber.Status != CommercialStatus.Active || (subscriber.Billing != ConnectionRequests.Manual && !await (from member in db.SubscriberMemberships
                join user in db.Users on member.UserId equals user.Id
                where member.SubscriberId == subscriberId && member.RoleId == "owner" && user.Kind == IdentityKind.Customer &&
                    user.Status == IdentityStatus.Verified select member).AnyAsync(ct)))
            return ApiSupport.Problem(409, "Company onboarding requires an active subscriber and verified account owner");
        if (!await new CreditEngine(db).AllowsOperations(subscriberId, DateTimeOffset.UtcNow, ct))
            return ApiSupport.Problem(409, "The client's account does not allow new company files");
        var operation = input.OperationId.GetValueOrDefault();
        if (storage.Required && operation == Guid.Empty)
            return ApiSupport.Invalid("operationId", "Supply a company creation operation ID.");
        var requestHash = operation != Guid.Empty ? CompanyDatabases.RequestHash(input) : null;
        if (requestHash is not null)
        {
            var prior = await db.Set<CompanyDatabaseBinding>().AsNoTracking()
                .SingleOrDefaultAsync(x => x.SubscriberId == subscriberId && x.OperationId == operation, ct);
            if (prior is not null)
            {
                if (prior.RequestHash != requestHash)
                    return ApiSupport.Problem(409, "This company setup operation already has different details.");
                var existing = await db.Companies.AsNoTracking().SingleAsync(x => x.SubscriberId == subscriberId && x.Id == prior.CompanyId, ct);
                var headOffice = await db.Branches.AsNoTracking().Where(x => x.SubscriberId == subscriberId && x.CompanyId == existing.Id)
                    .OrderByDescending(x => x.Type == "HeadOffice").ThenBy(x => x.Id).Select(x => x.Id).FirstAsync(ct);
                return Results.Json(new { existing.Id, existing.Code, existing.RegisteredName, branchId = headOffice, databaseProvisioned = true },
                    statusCode: StatusCodes.Status201Created);
            }
        }
        if (numbering.Length == 0 && (!subscriber.DevelopmentFixture || await db.Set<ConnectionRequest>()
            .AnyAsync(x => x.SubscriberId == subscriberId && x.Profile != null, ct)))
            return ApiSupport.Invalid("numbering", "Configure Sales Invoice, Credit Memo, and Sales Order numbering before creating the company.");
        var reference = await ActiveRdo(db, input.Taxpayer.RdoCode, http, ct);
        var branchReference = input.Branch.RdoCode is { Length: > 0 } code ? await ActiveRdo(db, code, http, ct) : null;
        if (reference is null || (!subscriber.DevelopmentFixture && (reference.DevelopmentFixture || branchReference?.DevelopmentFixture == true)) ||
            (input.Branch.RdoCode is { Length: > 0 } && branchReference is null))
            return ApiSupport.Invalid("rdoCode", "Choose an active registered RDO from the reference list.");
        if (await db.Companies.CountAsync(x => x.SubscriberId == subscriberId, ct) >= subscriber.CompanyLimit)
            return ApiSupport.Problem(409, "Company file allowance reached");

        var binding = storage.Required ? CompanyDatabases.Bind(subscriberId, operation, requestHash!) : null;
        var company = new Company { Id = binding?.CompanyId ?? Guid.NewGuid(), SubscriberId = subscriberId,
            CreatedAt = DateTimeOffset.UtcNow, ConfigurationStatus = ConfigurationStatus.Configured, HasBranches = input.HasBranches };
        ApplyCompany(company, input.Company);
        company.Logo = input.Logo;
        var taxpayer = new TaxpayerProfile { SubscriberId = subscriberId, CompanyId = company.Id };
        ApplyTax(taxpayer, input.Taxpayer);
        var branch = new Branch { SubscriberId = subscriberId, CompanyId = company.Id };
        ApplyBranch(branch, input.Branch);
        db.AddRange(company, taxpayer, branch, Assignment(company, null, reference, input.Taxpayer.EffectiveFrom));
        if (branchReference is not null) db.RdoAssignments.Add(Assignment(company, branch.Id, branchReference, input.Taxpayer.EffectiveFrom));
        var documentSettings = new Modules.Documents.DocumentSettings(db);
        try
        {
            foreach (var series in numbering)
                await documentSettings.AddSeries(subscriberId, company.Id, http.UserId(), series.Type,
                    new(null, series.EffectiveFrom, series.Prefix, series.Digits, series.InitialNumber, 0), ct);
        }
        catch (Modules.MasterData.MasterValidation error)
        {
            return ApiSupport.Invalid(error.Field, error.Message);
        }
        db.Audit("CompanyConfigured", http.UserId(), subscriberId, company.Id);
        if (input.InvoicePermit is { } approved)
        {
            db.Add(InvoicePermits.Version(subscriberId, company.Id, http.UserId(), approved with { BranchId = null }));
            db.Audit("Documents.InvoicePermitPublished", http.UserId(), subscriberId, company.Id);
        }
        if (binding is not null) db.Add(binding);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException error) when (ApiSupport.IsUniqueViolation(error)) { return ApiSupport.Problem(409, "Company file code already exists"); }
        if (binding is not null) await storage.Provision(binding, ct);
        await transaction.CommitAsync(ct);
        return Results.Json(new { company.Id, company.Code, company.RegisteredName, branchId = branch.Id, databaseProvisioned = binding is not null },
            statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> SetCompanyArchived(Guid subscriberId, Guid companyId, bool archive,
        HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        var company = await VendorCompany(db, http, subscriberId, companyId, ct);
        if (company is null) return TenantAccess.Missing();
        if (archive != company.ArchivedAt.HasValue)
        {
            company.ArchivedAt = archive ? DateTimeOffset.UtcNow : null;
            db.Audit(archive ? "CompanyArchived" : "CompanyRestored", http.UserId(), subscriberId, companyId, companyId);
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> UpdateCompany(Guid subscriberId, Guid companyId, CompanyInput input, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        var company = await VendorCompany(db, http, subscriberId, companyId, ct);
        if (company is null) return TenantAccess.Missing();
        if (ValidateCompany(input) is { } error) return error;
        var prior = new CompanyInput(company.Code, company.RegisteredName, company.TradeName, company.BusinessClassification,
            company.Address, company.Email, company.Phone);
        ApplyCompany(company, input);
        db.AuditSettings("CompanyInformationUpdated", http.UserId(), subscriberId, companyId, companyId, null,
            ("Company code", prior.Code, company.Code), ("Registered name", prior.RegisteredName, company.RegisteredName),
            ("Trade name", prior.TradeName, company.TradeName), ("Business classification", prior.BusinessClassification, company.BusinessClassification),
            ("Registered address", prior.Address, company.Address), ("Company email", prior.Email, company.Email), ("Company phone", prior.Phone, company.Phone));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ApiSupport.IsUniqueViolation(ex)) { return ApiSupport.Problem(409, "Company file code already exists"); }
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> UpdateBranding(Guid subscriberId, Guid companyId, CompanyBrandingInput input, HttpContext http,
        EfiscalDbContext db, CancellationToken ct)
    {
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        var company = await VendorCompany(db, http, subscriberId, companyId, ct);
        if (company is null) return TenantAccess.Missing();
        if (!TemplateRules.ValidLogo(input.Logo))
            return ApiSupport.Invalid("logo", TemplateRules.LogoSizeMessage);
        var oldLogo = company.Logo;
        company.Logo = input.Logo;
        db.AuditSettings("CompanyBrandingUpdated", http.UserId(), subscriberId, companyId, companyId, null,
            ("Company logo", oldLogo is null ? "None" : "Uploaded",
                company.Logo is null ? "None" : oldLogo is not null && oldLogo != company.Logo ? "Replaced" : "Uploaded"));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> UpdateTaxpayer(Guid subscriberId, Guid companyId, TaxpayerInput input, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        var company = await VendorCompany(db, http, subscriberId, companyId, ct);
        if (company is null) return TenantAccess.Missing();
        if (ValidateTax(input) is { } error) return error;
        var reference = await ActiveRdo(db, input.RdoCode, http, ct);
        if (reference is null) return ApiSupport.Invalid("rdoCode", "Choose an active registered RDO from the reference list.");
        var taxpayer = (await db.TaxpayerProfiles.FindAsync([subscriberId, companyId], ct))!;
        if (!string.IsNullOrWhiteSpace(input.PermitReference) && input.PermitReference.Trim() != taxpayer.PermitReference)
            return ApiSupport.Problem(403, "Only an authorized EMBM vendor can edit permit details.");
        var current = await db.RdoAssignments.SingleOrDefaultAsync(x => x.SubscriberId == subscriberId && x.CompanyId == companyId && x.BranchId == null && x.EffectiveUntil == null, ct);
        if (current?.Code != reference.Code)
        {
            if (current is not null && input.EffectiveFrom <= current.EffectiveFrom) return ApiSupport.Invalid("effectiveFrom", "Choose a date after the previous assignment began.");
            if (current is not null)
            {
                current.EffectiveUntil = input.EffectiveFrom;
                await db.SaveChangesAsync(ct);
            }
            db.RdoAssignments.Add(Assignment(company, null, reference, input.EffectiveFrom));
        }
        var priorVatStatus = taxpayer.VatStatus;
        ApplyTax(taxpayer, input with { PermitReference = taxpayer.PermitReference });
        db.AuditSettings("TaxpayerRegistrationUpdated", http.UserId(), subscriberId, companyId, companyId, null,
            ("VAT registration", priorVatStatus, taxpayer.VatStatus), ("Registered RDO", current?.Code, reference.Code));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Branches(Guid subscriberId, Guid companyId, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (await TenantAccess.CompanyAsync(db, http, subscriberId, companyId, Permissions.BranchView, ct, existingRecords: true) is null) return TenantAccess.Missing();
        return Results.Ok(await BranchQuery(db, subscriberId, companyId).OrderBy(x => x.Code).ToListAsync(ct));
    }

    private static async Task<IResult> GetBranch(Guid subscriberId, Guid companyId, Guid branchId, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (await TenantAccess.CompanyAsync(db, http, subscriberId, companyId, Permissions.BranchView, ct, existingRecords: true) is null) return TenantAccess.Missing();
        var branch = await BranchQuery(db, subscriberId, companyId).SingleOrDefaultAsync(x => x.Id == branchId, ct);
        return branch is null ? TenantAccess.Missing() : Results.Ok(branch);
    }

    private static async Task<IResult> SaveBranch(Guid subscriberId, Guid companyId, Guid? branchId, BranchInput input, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        var company = await VendorCompany(db, http, subscriberId, companyId, ct);
        if (company is null) return TenantAccess.Missing();
        if (ValidateBranch(input) is { } error) return error;
        var branch = branchId is null ? new Branch { SubscriberId = subscriberId, CompanyId = companyId }
            : await BranchQuery(db, subscriberId, companyId).SingleOrDefaultAsync(x => x.Id == branchId, ct);
        if (branch is null) return TenantAccess.Missing();

        var current = await db.RdoAssignments.SingleOrDefaultAsync(x => x.SubscriberId == subscriberId && x.CompanyId == companyId &&
            x.BranchId == branch.Id && x.EffectiveUntil == null, ct);
        var newCode = string.IsNullOrWhiteSpace(input.RdoCode) ? null : input.RdoCode.Trim();
        if (newCode != current?.Code)
        {
            var reference = newCode is null ? null : await ActiveRdo(db, newCode, http, ct);
            if (newCode is not null && reference is null) return ApiSupport.Invalid("rdoCode", "Choose an active registered RDO.");
            var effectiveDate = ManilaDate();
            if (current is not null)
            {
                if (effectiveDate <= current.EffectiveFrom) return ApiSupport.Invalid("rdoCode", "This RDO assignment cannot be replaced on its first effective day.");
                current.EffectiveUntil = effectiveDate;
                await db.SaveChangesAsync(ct);
            }
            if (reference is not null) db.RdoAssignments.Add(Assignment(company, branch.Id, reference, effectiveDate));
        }
        if (branchId is null) db.Branches.Add(branch);
        var prior = branchId is null ? null : new BranchInput(branch.Type, branch.Code, branch.Name, branch.Address,
            branch.TaxRegistration, current?.Code, branch.Contact, branch.RequireClass);
        ApplyBranch(branch, input);
        db.AuditSettings(branchId is null ? "BranchCreated" : "BranchUpdated", http.UserId(), subscriberId, companyId, branch.Id, branch.Id,
            ("Branch type", prior?.Type, branch.Type), ("Branch code", prior?.Code, branch.Code), ("Branch name", prior?.Name, branch.Name),
            ("Branch address", prior?.Address, branch.Address), ("Registered RDO", prior?.RdoCode, newCode),
            ("Require class", prior?.RequireClass?.ToString(), branch.RequireClass.ToString()));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ApiSupport.IsUniqueViolation(ex)) { return ApiSupport.Problem(409, "Branch code or head office already exists"); }
        await transaction.CommitAsync(ct);
        return branchId is null ? Results.Created($"/api/workspace/{subscriberId}/companies/{companyId}/branches/{branch.Id}", branch)
            : Results.NoContent();
    }

    private static async Task<IResult> UploadEvidence(Guid subscriberId, Guid companyId, HttpContext http, EfiscalDbContext db,
        CompanyRegistrationEvidence registrationEvidence, CancellationToken ct)
    {
        await using var transaction = await db.LockSubscriberAsync(subscriberId, ct);
        if (await TenantAccess.CompanyAsync(db, http, subscriberId, companyId, Permissions.CompanyManage, ct) is null) return TenantAccess.Missing();
        if (!http.Request.HasFormContentType) return ApiSupport.Invalid("file", "Attach a PDF registration evidence file.");
        var form = await http.Request.ReadFormAsync(ct);
        var file = form.Files.GetFile("file");
        if (file is null || file.Length is < 6 or > 2_097_152 || form.Files.Count != 1)
            return ApiSupport.Invalid("file", "Attach one PDF no larger than 2 MB.");
        using var memory = new MemoryStream((int)file.Length);
        await file.CopyToAsync(memory, ct);
        var bytes = memory.ToArray();
        if (!bytes.AsSpan().StartsWith("%PDF-"u8)) return ApiSupport.Invalid("file", "Attach a PDF registration evidence file.");
        var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        var evidence = new RegistrationEvidence { SubscriberId = subscriberId, CompanyId = companyId,
            Name = ApiSupport.Text(name, 120) ? name : "Registration evidence.pdf", Content = bytes, UploadedAt = DateTimeOffset.UtcNow };
        if (!await registrationEvidence.Save(evidence, http.UserId(), ct))
            return ApiSupport.Problem(409, "Registration evidence limit reached");
        await transaction.CommitAsync(ct);
        return Results.Ok(new { evidence.Id, evidence.Name });
    }

    private static IQueryable<Branch> BranchQuery(EfiscalDbContext db, Guid tenant, Guid company) =>
        db.Branches.Where(x => x.SubscriberId == tenant && x.CompanyId == company);
    private static Task<RdoReference?> ActiveRdo(EfiscalDbContext db, string code, HttpContext http, CancellationToken ct)
    {
        var development = http.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
        return db.RdoReferences.SingleOrDefaultAsync(x => x.Code == code.Trim() && x.Active && (development || !x.DevelopmentFixture), ct);
    }
    private static RdoAssignment Assignment(Company company, Guid? branch, RdoReference reference, DateOnly from) =>
        new() { SubscriberId = company.SubscriberId, CompanyId = company.Id, BranchId = branch, Code = reference.Code, Name = reference.Name, EffectiveFrom = from };

    private static IResult? ValidateCompany(CompanyInput? i)
    {
        if (i is null || !ValidCode(i.Code)) return ApiSupport.Invalid("code", "Enter a company file code using 2–20 letters, digits or hyphens.");
        if (!ApiSupport.Text(i.RegisteredName, 150) || !ApiSupport.Optional(i.TradeName, 150) || !ApiSupport.Text(i.Address, 300) || !ApiSupport.Text(i.BusinessClassification, 60))
            return ApiSupport.Invalid("registeredName", "Enter registered name, classification and address within the field limits.");
        if (!ApiSupport.Email(i.Email) || !ApiSupport.Text(i.Phone, 30)) return ApiSupport.Invalid("email", "Enter a valid business email and contact number.");
        return null;
    }

    private static IResult? ValidateTax(TaxpayerInput? i)
    {
        if (i is null || !ValidTin(i.Tin)) return ApiSupport.Invalid("tin", "Enter a 9- or 12-digit TIN, with optional hyphens.");
        if (i.VatStatus is not ("VAT" or "NonVAT" or "Exempt") || !ApiSupport.Text(i.RdoCode, 10)) return ApiSupport.Invalid("rdoCode", "Select a VAT status and registered RDO.");
        if (i.EffectiveFrom < new DateOnly(1900, 1, 1) || i.EffectiveFrom > ManilaDate()) return ApiSupport.Invalid("effectiveFrom", "Choose a valid effective date through today in Manila.");
        if (!ApiSupport.Optional(i.RegistrationDetails, 500) || !ApiSupport.Optional(i.PermitReference, 120)) return ApiSupport.Invalid("registrationDetails", "Registration details exceed the field limits.");
        return null;
    }
    internal static bool ValidTin(string? tin) => ApiSupport.Text(tin, 16) && TinPattern().IsMatch(tin!.Trim());

    private static IResult? ValidateBranch(BranchInput? i) => i is null || !ValidCode(i.Code) || i.Type is not ("HeadOffice" or "Branch") ||
        !ApiSupport.Text(i.Name, 150) || !ApiSupport.Text(i.Address, 300) || !ApiSupport.Optional(i.TaxRegistration, 120) ||
        !ApiSupport.Optional(i.RdoCode, 10) || !ApiSupport.Optional(i.Contact, 80)
        ? ApiSupport.Invalid("branch", "Enter a branch type, valid code, name and address within the field limits.") : null;

    private static void ApplyCompany(Company c, CompanyInput i) =>
        (c.Code, c.RegisteredName, c.TradeName, c.BusinessClassification, c.Address, c.Email, c.Phone) =
        (i.Code.Trim().ToUpperInvariant(), i.RegisteredName.Trim(), i.TradeName?.Trim(), i.BusinessClassification.Trim(), i.Address.Trim(), i.Email.Trim(), i.Phone.Trim());
    private static void ApplyTax(TaxpayerProfile t, TaxpayerInput i) =>
        (t.Tin, t.VatStatus, t.RegistrationDetails, t.PermitReference, t.VerificationStatus, t.IssuanceStatus) =
        (i.Tin.Trim(), i.VatStatus, i.RegistrationDetails?.Trim(), i.PermitReference?.Trim(), VerificationStatus.NotVerified, IssuanceStatus.Disabled);
    private static void ApplyBranch(Branch b, BranchInput i)
    {
        (b.Type, b.Code, b.Name, b.Address, b.TaxRegistration, b.Contact) =
            (i.Type, i.Code.Trim().ToUpperInvariant(), i.Name.Trim(), i.Address.Trim(), i.TaxRegistration?.Trim(), i.Contact?.Trim());
        if (i.RequireClass is bool requireClass) b.RequireClass = requireClass;
    }

    private static bool ValidCode(string? code) => ApiSupport.Text(code, 20) && CodePattern().IsMatch(code!.Trim());
    internal static DateOnly ManilaDate() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "Asia/Manila").DateTime);
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9-]{1,19}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
    [GeneratedRegex("^[0-9]{3}-?[0-9]{3}-?[0-9]{3}(?:-?[0-9]{3})?$", RegexOptions.CultureInvariant)]
    private static partial Regex TinPattern();
}
