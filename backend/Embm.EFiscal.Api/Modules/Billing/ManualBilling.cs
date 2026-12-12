using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.Billing;

public sealed class ManualBillingTerm
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubscriberId { get; set; }
    public int Revision { get; set; }
    public decimal? InvoiceRate { get; set; }
    public Guid ActorId { get; set; }
    public DateTimeOffset EffectiveAt { get; set; }
}

internal record ManualBillingChange(int Revision, string Mode, decimal? InvoiceRate);

internal static class ManualBilling
{
    public static Task<ManualBillingTerm?> Current(EfiscalDbContext db, Guid subscriber, CancellationToken ct) =>
        db.ManualBillingTerms.AsNoTracking().Where(x => x.SubscriberId == subscriber)
            .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);

    public static void Configure(ModelBuilder model)
    {
        var term = model.Entity<ManualBillingTerm>();
        term.HasAlternateKey(x => new { x.SubscriberId, x.Id });
        term.HasIndex(x => new { x.SubscriberId, x.Revision }).IsUnique();
        term.HasOne<Subscriber>().WithMany().HasForeignKey(x => x.SubscriberId).OnDelete(DeleteBehavior.Restrict);
        term.Property(x => x.InvoiceRate).HasPrecision(10, 2);
        term.ToTable(t => t.HasCheckConstraint("CK_ManualBillingTerms", """
            "Revision" > 0 AND ("InvoiceRate" IS NULL OR "InvoiceRate" > 0)
            """));
    }

    private static Task<bool> IsManual(EfiscalDbContext db, Guid subscriber, IWebHostEnvironment env, CancellationToken ct) =>
        db.Subscribers.AnyAsync(x => x.Id == subscriber && x.DevelopmentFixture == env.IsDevelopment()
            && x.Billing == ConnectionRequests.Manual, ct);

    public static async Task<IResult> Read(Guid subscriber, int? year, int? month, EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        var manilaNow = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        var selectedYear = year ?? manilaNow.Year;
        if (selectedYear is < 2000 or > 9998 || month is < 1 or > 12)
            return ApiSupport.Invalid("period", "Use a calendar year and an optional month from 1 to 12.");
        if (!await IsManual(db, subscriber, env, ct)) return Results.NotFound();
        var current = await Current(db, subscriber, ct);
        var start = new DateTimeOffset(selectedYear, month ?? 1, 1, 0, 0, 0, manilaNow.Offset);
        var end = month.HasValue ? start.AddMonths(1) : start.AddYears(1);
        var startUtc = start.ToUniversalTime();
        var endUtc = end.ToUniversalTime();
        var rates = await (from document in db.FiscalDocuments.AsNoTracking()
                           join term in db.ManualBillingTerms.AsNoTracking()
                               on new { document.SubscriberId, Id = document.ManualBillingTermId }
                               equals new { term.SubscriberId, Id = (Guid?)term.Id }
                           where document.SubscriberId == subscriber && document.Type == "SalesInvoice"
                               && document.CommittedAt >= startUtc && document.CommittedAt < endUtc && term.InvoiceRate != null
                           group document by term.InvoiceRate into usage
                           orderby usage.Key
                           select new { rate = usage.Key!.Value, invoices = usage.LongCount() }).ToArrayAsync(ct);
        return Results.Ok(new { terms = Terms(current), currency = "PHP", year = selectedYear, month,
            invoices = rates.Sum(x => x.invoices), total = rates.Sum(x => x.rate * x.invoices), rates });
    }

    public static async Task<IResult> Update(Guid subscriber, ManualBillingChange input, HttpContext http,
        EfiscalDbContext db, IWebHostEnvironment env, CancellationToken ct)
    {
        if (input.Mode switch
            {
                "credits" => input.InvoiceRate is not null,
                "payAsYouGo" => input.InvoiceRate is not decimal rate || rate > 99_999_999.99m || !BillingEndpoints.ValidMoney(rate),
                _ => true
            })
            return ApiSupport.Invalid("invoiceRate", "Choose prepaid credits or enter a positive PHP rate with up to two decimal places.");
        if (!await IsManual(db, subscriber, env, ct)) return Results.NotFound();
        await using var tx = await db.LockSubscriberAsync(subscriber, ct);
        if (!await IsManual(db, subscriber, env, ct)) return Results.NotFound();
        var current = await Current(db, subscriber, ct);
        if (current?.InvoiceRate == input.InvoiceRate) return Results.Ok(Terms(current));
        if ((current?.Revision ?? 0) != input.Revision)
            return ApiSupport.Problem(409, "Billing terms changed. Refresh before saving.");
        var term = new ManualBillingTerm { SubscriberId = subscriber, Revision = input.Revision + 1,
            InvoiceRate = input.InvoiceRate, ActorId = http.UserId(), EffectiveAt = DateTimeOffset.UtcNow };
        db.ManualBillingTerms.Add(term);
        db.Audit("Billing.ManualTermsPublished", term.ActorId, subscriber, term.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(Terms(term));
    }

    private static object Terms(ManualBillingTerm? term) =>
        new { revision = term?.Revision ?? 0, invoiceRate = term?.InvoiceRate, effectiveAt = term?.EffectiveAt };
}
