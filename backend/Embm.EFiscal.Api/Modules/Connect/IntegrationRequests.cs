using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.Connect.ConnectorRules;

namespace Embm.EFiscal.Api.Modules.Connect;

internal sealed class IntegrationRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubscriberId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid ConnectorId { get; set; }
    public Connector Connector { get; set; } = null!;
    public string Status { get; set; } = IntegrationRequests.Pending;
    public Guid RequestedBy { get; set; }
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}

internal static class IntegrationRequests
{
    internal const string Pending = "Pending";
    internal const string Approved = "Approved";
    internal const string Declined = "Declined";

    internal static void Configure(ModelBuilder model)
    {
        var row = model.Entity<IntegrationRequest>().ToTable("IntegrationRequests", table => table.HasCheckConstraint(
            "CK_IntegrationRequests_Status", "\"Status\" IN ('Pending','Approved','Declined')"));
        row.HasKey(x => x.Id);
        row.HasIndex(x => new { x.SubscriberId, x.CompanyId, x.ConnectorId }).IsUnique();
        row.HasIndex(x => new { x.Status, x.RequestedAt });
        row.Property(x => x.Status).HasMaxLength(12);
        row.HasOne(x => x.Connector).WithMany().HasForeignKey(x => x.ConnectorId).OnDelete(DeleteBehavior.Restrict);
        row.HasOne<Company>().WithMany().HasForeignKey(x => new { x.SubscriberId, x.CompanyId })
            .HasPrincipalKey(x => new { x.SubscriberId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }

    internal static IQueryable<IntegrationRequest> Company(EfiscalDbContext db, Guid subscriber, Guid company) =>
        db.Set<IntegrationRequest>().Where(x => x.SubscriberId == subscriber && x.CompanyId == company);

    internal static Task<bool> Allowed(EfiscalDbContext db, Guid subscriber, Guid company, string code, CancellationToken ct) =>
        Company(db, subscriber, company).AnyAsync(x => x.Status == Approved && x.Connector.Code == code &&
            !x.Connector.Disabled && x.Connector.Lifecycle != "Retired", ct);

    internal static void MapVendor(RouteGroupBuilder onboarding)
    {
        onboarding.MapGet("/integration-requests", Queue);
        onboarding.MapPost("/integration-requests/{id:guid}/decision", Decide);
    }

    private static IQueryable<IntegrationRequest> VendorScope(EfiscalDbContext db, IWebHostEnvironment environment) =>
        db.Set<IntegrationRequest>().Where(row => db.Subscribers.Any(account => account.Id == row.SubscriberId &&
            account.DevelopmentFixture == environment.IsDevelopment()));

    private static async Task<IResult> Queue(string? status, EfiscalDbContext db, ConnectionRuntime runtime, IWebHostEnvironment env, CancellationToken ct)
    {
        status ??= Pending;
        if (status is not (Pending or Approved or Declined)) return ApiSupport.Invalid("status", "Choose a request status.");
        var rows = await (from request in VendorScope(db, env).AsNoTracking()
                          join file in db.Companies.AsNoTracking() on new { request.SubscriberId, Id = request.CompanyId }
                              equals new { file.SubscriberId, file.Id }
                          join version in runtime.Catalog().AsNoTracking() on request.ConnectorId equals version.ConnectorId
                          where request.Status == status
                          orderby request.RequestedAt descending, request.Id
                          select new { Request = request, file.RegisteredName, file.Code, Version = version }).Take(200).ToArrayAsync(ct);
        return Results.Ok(new { items = rows.Select(row => new { row.Request.Id, row.Request.Status, row.Request.RequestedAt,
            row.Request.ReviewedAt, company = row.RegisteredName, companyCode = row.Code, connector = Read(row.Version).Name,
            row.Version.Category, canApprove = !row.Version.Connector.Disabled && row.Version.Connector.Lifecycle == null }) });
    }

    private sealed record Decision(string? Status, DateTimeOffset RequestedAt);

    private static async Task<IResult> Decide(Guid id, Decision input, HttpContext http, EfiscalDbContext db,
        ConnectionRuntime runtime, IWebHostEnvironment env, CancellationToken ct)
    {
        if (input.Status is not (Approved or Declined)) return ApiSupport.Invalid("status", "Choose Approve or Decline.");
        var scope = VendorScope(db, env);
        var subscriber = await scope.Where(row => row.Id == id).Select(row => (Guid?)row.SubscriberId).SingleOrDefaultAsync(ct);
        if (subscriber is null) return TenantAccess.Missing();
        await using var tx = await db.LockSubscriberAsync(subscriber.Value, ct);
        var request = await scope.SingleOrDefaultAsync(row => row.Id == id, ct);
        if (request is null) return TenantAccess.Missing();
        if (request.Status != Pending || request.RequestedAt != input.RequestedAt)
            return ApiSupport.Problem(409, "This request has changed. Reload it before reviewing.");
        if (input.Status == Approved && !await runtime.Catalog().AnyAsync(v => v.ConnectorId == request.ConnectorId &&
            !v.Connector.Disabled && v.Connector.Lifecycle == null, ct))
            return ApiSupport.Problem(409, "The connector must be published and available before approval.");
        request.Status = input.Status;
        request.ReviewedBy = http.UserId();
        request.ReviewedAt = DateTimeOffset.UtcNow;
        db.Audit("Connections.IntegrationRequest" + request.Status, http.UserId(), request.SubscriberId, request.Id, request.CompanyId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}

internal static partial class ClientConnectEndpoints
{
    private static async Task<IResult> RequestIntegration(Guid subscriber, Guid company, string code, HttpContext http,
        EfiscalDbContext db, ConnectionRuntime runtime, CancellationToken ct)
    {
        var version = await runtime.Catalog().AsNoTracking().SingleOrDefaultAsync(v => v.Connector.Code == code &&
            !v.Connector.Disabled && v.Connector.Lifecycle == null, ct);
        if (version is null || IsMock(version.Adapter) && !MockAccess(http)) return TenantAccess.Missing();
        var request = await IntegrationRequests.Company(db, subscriber, company).SingleOrDefaultAsync(x => x.ConnectorId == version.ConnectorId, ct);
        if (request is { Status: IntegrationRequests.Pending or IntegrationRequests.Approved }) return Results.Ok(new { request.Id, request.Status });
        if (request is null)
        {
            request = new IntegrationRequest { SubscriberId = subscriber, CompanyId = company, ConnectorId = version.ConnectorId };
            db.Add(request);
        }
        request.Status = IntegrationRequests.Pending;
        request.RequestedBy = http.UserId();
        request.RequestedAt = DateTimeOffset.UtcNow;
        request.ReviewedBy = null;
        request.ReviewedAt = null;
        db.Audit("Connections.IntegrationRequested", http.UserId(), subscriber, request.Id, company);
        return Results.Ok(new { request.Id, request.Status });
    }
}
