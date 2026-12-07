using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Reporting;

internal sealed class CompanyReportingSetting
{
    public Guid SubscriberId { get; init; }
    public Guid CompanyId { get; init; }
    public int? ConnectorVersion { get; set; }
    public Guid UpdatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

internal static class CompanyReportingSettings
{
    private sealed record Change(int? ConnectorVersion);

    internal static void Configure(ModelBuilder model)
    {
        model.Entity<CompanyReportingSetting>(e =>
        {
            e.ToTable("CompanyReportingSettings");
            e.HasKey(x => new { x.SubscriberId, x.CompanyId });
            e.HasOne<Company>().WithMany().HasForeignKey(x => new { x.SubscriberId, x.CompanyId })
                .HasPrincipalKey(x => new { x.SubscriberId, x.Id }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RegulatoryConnectorVersion>().WithMany().HasForeignKey(x => x.ConnectorVersion)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    internal static void MapCompanyReportingSettings(this WebApplication app)
    {
        var group = app.MapGroup("/api/workspace/{subscriber:guid}/companies/{company:guid}/reporting/settings")
            .RequireAuthorization("customer").AddEndpointFilter(ApiSupport.Protect);
        group.MapGet("/", Read);
        group.MapPut("/", Save);
    }

    private static async Task<IResult> Read(Guid subscriber, Guid company, HttpContext http, EfiscalDbContext db,
        IWebHostEnvironment environment, CancellationToken ct)
    {
        if (await DocumentEndpoints.Access(subscriber, company, Permissions.CompanyManage, http, db, ct) is not { } access)
            return TenantAccess.Missing();
        var setting = await db.Set<CompanyReportingSetting>().FindAsync([subscriber, company], ct);
        var simulation = environment.IsDevelopment() && access.Grant.Subscriber.DevelopmentFixture;
        var activeVersion = simulation ? await ActiveVersion(db, ct) : null;
        return Results.Ok(new { setting, activeVersion, simulation, governmentStatus = "NotSubmitted" });
    }

    private static async Task<IResult> Save(Guid subscriber, Guid company, Change input, HttpContext http,
        EfiscalDbContext db, IWebHostEnvironment environment, CancellationToken ct)
    {
        await using var tx = await db.LockSubscriberAsync(subscriber, ct);
        if (!environment.IsDevelopment() ||
            await DocumentEndpoints.Access(subscriber, company, Permissions.CompanyManage, http, db, ct) is not { } access ||
            !access.Grant.Subscriber.DevelopmentFixture) return TenantAccess.Missing();
        if (input.ConnectorVersion is not null && input.ConnectorVersion != await ActiveVersion(db, ct))
            return ApiSupport.Invalid("connectorVersion", "Choose the active approved simulation version.");

        var existing = await db.Set<CompanyReportingSetting>().FindAsync([subscriber, company], ct);
        var setting = existing ?? new CompanyReportingSetting { SubscriberId = subscriber, CompanyId = company };
        setting.ConnectorVersion = input.ConnectorVersion;
        setting.UpdatedBy = http.UserId();
        setting.UpdatedAt = DateTimeOffset.UtcNow;
        if (existing is null) db.Add(setting);
        db.Audit(input.ConnectorVersion is null ? "Reporting.CompanyPreparationOnly" : "Reporting.CompanySimulatorSelected",
            setting.UpdatedBy, subscriber, company);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(setting);
    }

    private static Task<int?> ActiveVersion(EfiscalDbContext db, CancellationToken ct) =>
        RegulatoryConnector.LatestEvents(db).Where(x => x.State == "Active").Select(x => (int?)x.Version).SingleOrDefaultAsync(ct);
}
