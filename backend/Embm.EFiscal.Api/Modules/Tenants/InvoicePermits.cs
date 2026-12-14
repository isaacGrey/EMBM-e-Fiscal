using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Documents;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Reporting;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace Embm.EFiscal.Api.Modules.Tenants;

internal sealed class InvoicePermitVersion
{
    public Guid SubscriberId { get; set; }
    public Guid CompanyId { get; set; }
    public int Revision { get; set; }
    public required string PermitNumber { get; set; }
    public DateOnly IssuedOn { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly ValidThrough { get; set; }
    public required string Prefix { get; set; }
    public int Digits { get; set; }
    public long FirstSerial { get; set; }
    public long LastSerial { get; set; }
    public string? AuthorityToPrint { get; set; }
    public DateOnly? AuthorityToPrintIssuedOn { get; set; }
    public string? AccreditationNumber { get; set; }
    public string? Ocn { get; set; }
    public Guid? BranchId { get; set; }
    public Guid ActorId { get; set; }
    public DateTimeOffset SavedAt { get; set; }

    public InvoicePermitStamp Snapshot() => new(Revision, PermitNumber, IssuedOn, ValidFrom, ValidThrough,
        Prefix, Digits, FirstSerial, LastSerial, AuthorityToPrint, AuthorityToPrintIssuedOn, AccreditationNumber, Ocn, BranchId);
}

internal record InvoicePermitStamp(int Revision, string PermitNumber, DateOnly IssuedOn, DateOnly ValidFrom, DateOnly ValidThrough,
    string Prefix, int Digits, long FirstSerial, long LastSerial, string? AuthorityToPrint,
    DateOnly? AuthorityToPrintIssuedOn, string? AccreditationNumber, string? Ocn = null, Guid? BranchId = null)
{
    public string? BlockReason(DocumentNumberSeries? series, long sequence, DateOnly invoiceDate, DateOnly issuanceDate)
    {
        if (invoiceDate < ValidFrom || invoiceDate > ValidThrough || issuanceDate < ValidFrom || issuanceDate > ValidThrough)
            return "The configured PTI must cover both the invoice date and issuance date.";
        if (series is null || series.Prefix != Prefix || series.Digits != Digits || sequence < FirstSerial || sequence > LastSerial)
            return "The next Sales Invoice number is outside the configured PTI series or approved serial range.";
        return null;
    }
}

public sealed record InvoicePermitInput(int ExpectedRevision, string? PermitNumber, DateOnly IssuedOn, DateOnly ValidFrom,
    DateOnly ValidThrough, string? Prefix, int Digits, long FirstSerial, long LastSerial, string? AuthorityToPrint,
    DateOnly? AuthorityToPrintIssuedOn, string? AccreditationNumber, bool ConfigureNumbering = false, string? Ocn = null, Guid? BranchId = null);

internal static class InvoicePermits
{
    public static Task<InvoicePermitVersion?> Current(EfiscalDbContext db, Guid subscriberId, Guid companyId, CancellationToken ct, Guid? branchId = null, bool companyFallback = false) =>
        db.Set<InvoicePermitVersion>().AsNoTracking()
            .Where(x => x.SubscriberId == subscriberId && x.CompanyId == companyId &&
                (x.BranchId == branchId || companyFallback && x.BranchId == null))
            .OrderByDescending(x => x.BranchId != null).ThenByDescending(x => x.Revision).FirstOrDefaultAsync(ct);

    public static void Map(RouteGroupBuilder onboarding)
    {
        onboarding.MapGet("/{subscriberId:guid}/companies/{companyId:guid}/invoice-permit", View);
        onboarding.MapPut("/{subscriberId:guid}/companies/{companyId:guid}/invoice-permit", Save);
    }

    internal static Task<Company?> VendorCompany(EfiscalDbContext db, Guid subscriberId, Guid companyId,
        IWebHostEnvironment environment, CancellationToken ct) =>
        (from company in db.Companies.AsNoTracking()
         join subscriber in db.Subscribers on company.SubscriberId equals subscriber.Id
         where subscriber.Id == subscriberId && company.Id == companyId && subscriber.DevelopmentFixture == environment.IsDevelopment()
         select company).SingleOrDefaultAsync(ct);

    private static async Task<IResult> View(Guid subscriberId, Guid companyId, Guid? branchId, EfiscalDbContext db, DocumentSettings settings,
        IWebHostEnvironment environment, CancellationToken ct)
    {
        var company = await VendorCompany(db, subscriberId, companyId, environment, ct);
        if (company is null) return TenantAccess.Missing();
        var branches = await db.Branches.AsNoTracking().Where(x => x.SubscriberId == subscriberId && x.CompanyId == companyId)
            .OrderBy(x => x.Code).Select(x => new { x.Id, x.Code, x.Name }).ToArrayAsync(ct);
        if (branchId.HasValue && branches.All(x => x.Id != branchId)) return TenantAccess.Missing();
        var permit = (await Current(db, subscriberId, companyId, ct, branchId))?.Snapshot();
        var today = RegulatoryEligibility.ManilaDate(DateTimeOffset.UtcNow);
        var date = permit is not null && permit.ValidFrom > today ? permit.ValidFrom : today;
        var series = await settings.Series(subscriberId, companyId).AsNoTracking()
            .Where(x => x.Type == "SalesInvoice" && x.BranchId == branchId && x.EffectiveFrom <= date)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        var next = series is null ? 0 : await settings.NextSequence(series, ct);
        var nextInvoiceNumber = series is null || next > DocumentSettings.Maximum(series.Digits)
            ? null : series.Prefix + next.ToString("D" + series.Digits, CultureInfo.InvariantCulture);
        return Results.Ok(new { company.RegisteredName, permit, branches, nextInvoiceNumber, numberingEffectiveFrom = series?.EffectiveFrom,
            numberingStatus = permit?.BlockReason(series, next, date, date) });
    }

    private static async Task<IResult> Save(Guid subscriberId, Guid companyId, InvoicePermitInput input, HttpContext http,
        EfiscalDbContext db, DocumentSettings settings, IWebHostEnvironment environment, CancellationToken ct)
    {
        if (await VendorCompany(db, subscriberId, companyId, environment, ct) is null) return TenantAccess.Missing();
        await using var tx = await db.LockSubscriberAsync(subscriberId, ct);
        if (input.BranchId is Guid branchId && !await db.Branches.AnyAsync(x =>
            x.SubscriberId == subscriberId && x.CompanyId == companyId && x.Id == branchId, ct))
            return TenantAccess.Missing();
        var current = await Current(db, subscriberId, companyId, ct, input.BranchId);
        if (input.ExpectedRevision != (current?.Revision ?? 0))
            return ApiSupport.Problem(409, "The permit settings changed. Reload before saving.");
        if (Validate(input) is { } error) return error;
        var row = Version(subscriberId, companyId, http.UserId(), input);
        row.Revision = 1 + (await db.Set<InvoicePermitVersion>().Where(x => x.SubscriberId == subscriberId && x.CompanyId == companyId)
            .MaxAsync(x => (int?)x.Revision, ct) ?? 0);
        if (input.ConfigureNumbering)
        {
            try { await ConfigureNumbering(settings, row, ct); }
            catch (MasterValidation failure) { return ApiSupport.Invalid(failure.Field, failure.Message); }
        }
        db.Add(row);
        db.Audit("Documents.InvoicePermitPublished", row.ActorId, subscriberId, companyId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(row.Snapshot());
    }

    internal static IResult? Validate(InvoicePermitInput input)
    {
        var prefix = input.Prefix?.Trim().ToUpperInvariant();
        if (!ValidReference(input.PermitNumber) ||
            (input.AuthorityToPrint is not null && !ValidReference(input.AuthorityToPrint)) ||
            (input.Ocn is not null && !ValidReference(input.Ocn)) ||
            (input.AccreditationNumber is not null && !ValidReference(input.AccreditationNumber)))
            return ApiSupport.Invalid("permitNumber", "Enter the PTI number and valid authorization references.");
        if (input.IssuedOn.Year < 2000 || input.ValidThrough.Year > 2199 || input.IssuedOn > input.ValidFrom ||
            input.ValidFrom > input.ValidThrough || (input.AuthorityToPrint is null) != (input.AuthorityToPrintIssuedOn is null) ||
            (input.AuthorityToPrintIssuedOn is DateOnly atp && atp.Year is < 2000 or > 2199))
            return ApiSupport.Invalid("validThrough", "Enter the issue date and inclusive validity dates. Supply both ATP number and date when applicable.");
        if (prefix is not { Length: >= 1 and <= 24 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '/') ||
            input.Digits is < 6 or > 12 || input.FirstSerial < 1 || input.LastSerial < input.FirstSerial ||
            input.LastSerial > DocumentSettings.Maximum(input.Digits))
            return ApiSupport.Invalid("serialRange", "Enter an approved prefix, a width of 6 to 12 digits and an inclusive serial range that fits the width.");
        return null;
    }

    internal static InvoicePermitVersion Version(Guid subscriberId, Guid companyId, Guid actor, InvoicePermitInput input) =>
        new()
        {
            SubscriberId = subscriberId, CompanyId = companyId, Revision = input.ExpectedRevision + 1,
            PermitNumber = input.PermitNumber!.Trim(), IssuedOn = input.IssuedOn, ValidFrom = input.ValidFrom, ValidThrough = input.ValidThrough,
            Prefix = input.Prefix!.Trim().ToUpperInvariant(), Digits = input.Digits, FirstSerial = input.FirstSerial, LastSerial = input.LastSerial,
            AuthorityToPrint = input.AuthorityToPrint?.Trim(), AuthorityToPrintIssuedOn = input.AuthorityToPrintIssuedOn,
            AccreditationNumber = input.AccreditationNumber?.Trim(), Ocn = input.Ocn?.Trim(), BranchId = input.BranchId, ActorId = actor, SavedAt = DateTimeOffset.UtcNow
        };

    private static async Task ConfigureNumbering(DocumentSettings settings, InvoicePermitVersion permit, CancellationToken ct)
    {
        var companySeries = settings.Series(permit.SubscriberId, permit.CompanyId).Where(x => x.Type == "SalesInvoice");
        var current = await companySeries.Where(x => x.BranchId == permit.BranchId).OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        var previousNext = await companySeries.Where(x => x.Prefix == permit.Prefix).MaxAsync(x => (long?)x.NextNumber, ct);
        var next = Math.Max(permit.FirstSerial, previousNext ?? 0);
        MasterRegistry.Need(next <= permit.LastSerial, "serialRange", "The approved range ends before the next available invoice number.");
        if (current is not null && current.Prefix == permit.Prefix && current.Digits == permit.Digits &&
            current.EffectiveFrom <= permit.ValidFrom && current.NextNumber == next)
            return;
        await settings.AddSeries(permit.SubscriberId, permit.CompanyId, permit.ActorId, "SalesInvoice",
            new(permit.BranchId, permit.ValidFrom, permit.Prefix, permit.Digits, next, current?.Revision ?? 0), ct);
    }

    private static bool ValidReference(string? value) => ApiSupport.Text(value, 80) && value!.All(c => !char.IsControl(c));
}
