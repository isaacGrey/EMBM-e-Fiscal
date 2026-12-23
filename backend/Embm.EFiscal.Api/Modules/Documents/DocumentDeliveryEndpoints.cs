using System.Globalization;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.CompanyConfiguration;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.Documents.DocumentRules;
using static Embm.EFiscal.Api.Modules.MasterData.MasterRegistry;

namespace Embm.EFiscal.Api.Modules.Documents;

internal static partial class DocumentEndpoints
{
    private static void MapDelivery(RouteGroupBuilder group, bool development)
    {
        group.MapPost("/{type}/pdf-preview", PreviewPdf).RequireRateLimiting("company-email-preview").WithMetadata(new CompanyActivity.TransientOperation());
        group.MapPost("/{type}/email-preview", PreviewEmail).WithMetadata(new CompanyActivity.TransientOperation());
        group.MapPost("/template-preview/{type}", PreviewLayout).RequireRateLimiting("company-email-preview");
        group.MapGet("/{type}/{id:guid}/pdf", Download);
        group.MapGet("/delivery-history", History);
        if (!development) return;
        group.MapPost("/{type}/{id:guid}/resend", Resend).RequireRateLimiting("company-email-preview");
        group.MapPost("/{type}/{id:guid}/retry-render", RetryRendering).RequireRateLimiting("company-email-preview");
        group.MapPost("/{type}/{id:guid}/retry-delivery/{job:guid}", RetryDelivery).RequireRateLimiting("company-email-preview");
    }

    private static async Task<IResult> PreviewPdf(Guid subscriber, Guid company, string type, DocumentInput input, HttpContext http,
        EfiscalDbContext db, DocumentAssembly assembly, DocumentCommitService service, DocumentPdf renderer, CancellationToken ct)
    {
        if (type is not ("SalesInvoice" or "CreditMemo")) return TenantAccess.Missing();
        // End the read-only transaction before rendering to prevent a lengthy rendering operation holding a database snapshot.
        FiscalDocument? document = null;
        var validation = await ReadPreview(subscriber, company, type, input, http, db, async scope =>
        {
            document = (await assembly.Prepare(scope.Company, http.UserId(), type, input, service.LocalFixture(scope.Grant), ct, scope.Grant.Grants.Contains("DiscountGroups.Manage"))).Document;
            return Results.NoContent();
        }, ct);
        if (document is null) return validation;
        return PdfResult(renderer, document, null, type);
    }

    private static Task<IResult> PreviewEmail(Guid subscriber, Guid company, string type, DocumentInput input, HttpContext http,
        EfiscalDbContext db, DocumentAssembly assembly, DocumentCommitService service, CancellationToken ct)
    {
        if (type is not ("SalesInvoice" or "CreditMemo")) return Task.FromResult(TenantAccess.Missing());
        return ReadPreview(subscriber, company, type, input, http, db, async scope =>
        {
            var doc = (await assembly.Prepare(scope.Company, http.UserId(), type, input, service.LocalFixture(scope.Grant), ct, scope.Grant.Grants.Contains("DiscountGroups.Manage"))).Document;
            var delivery = Read<DeliveryStamp>(doc.Snapshot.Delivery);
            var template = Read<DocumentTemplates>(doc.Snapshot.Templates).Email!;
            var message = DevelopmentDocumentMailbox.RenderEmail(doc, template.Content, delivery.Recipient, true);
            return Results.Ok(new { message.Subject, message.Body, message.Brand, message.Signature, message.Footer, delivery.Recipient, preview = true });
        }, ct);
    }

    private static async Task<IResult> PreviewLayout(Guid subscriber, Guid company, string type, string? variant, bool? includeFiscalExamples, HttpContext http,
        EfiscalDbContext db, DocumentPdf renderer, CancellationToken ct)
    {
        if (type is not ("SalesInvoice" or "CreditMemo") ||
            await Access(subscriber, company, Permissions.CompanyManage, http, db, ct) is not { } access)
            return TenantAccess.Missing();
        var layout = TemplateRules.Defaults(TemplateType(type)).Layout with { Logo = access.Company.Logo };
        if (type == "SalesInvoice")
        {
            var published = await FiscalDefaults.Current(db, ct);
            layout = FiscalDefaults.Style(published).Layout(published.InvoicePaper, access.Company.Logo);
        }
        if (!ValidInvoiceVariant(variant) || variant is not null && type != "SalesInvoice")
            return ApiSupport.Invalid("variant", "Choose a supported Sales Invoice format.");
        InvoicePermitStamp? practicePermit = null;
        if (includeFiscalExamples == true)
        {
            if (type != "SalesInvoice" || !access.Grant.Subscriber.DevelopmentFixture ||
                !http.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment())
                return TenantAccess.Missing();
            practicePermit = (await InvoicePermits.Current(db, subscriber, company, ct))?.Snapshot();
            if (practicePermit is null)
                return ApiSupport.Invalid("invoicePermit", "Configure a sample company invoice permit for the practice preview.");
        }
        return SampleLayout(renderer, layout, type, variant, practicePermit);
    }

    internal record PlatformInvoicePreview(string? Paper, InvoiceTemplateStyle? Style = null, string? Variant = null);

    internal static IResult PreviewPlatformInvoice(PlatformInvoicePreview input, DocumentPdf renderer)
    {
        var style = input.Style ?? new();
        if (!ValidInvoiceVariant(input.Variant)) return ApiSupport.Invalid("variant", "Choose a supported Sales Invoice format.");
        return FiscalDefaults.ValidPaper(input.Paper) && style.Valid(input.Paper!)
            ? SampleLayout(renderer, style.Layout(input.Paper!), "SalesInvoice", input.Variant, platformSample: true)
            : ApiSupport.Invalid("style", "Check the invoice appearance and use supported fields in invoice notes.");
    }

    private static bool ValidInvoiceVariant(string? variant) => variant is null or "B1" or "B2" or "B3" or "B4" or "B5";

    private static IResult SampleLayout(DocumentPdf renderer, PdfLayout layout, string type, string? variant,
        InvoicePermitStamp? practicePermit = null, bool platformSample = false)
    {
        var format = variant ?? "B1";
        var seller = new PartySnapshot("SAMPLE", "Harbor Supply · Sample", null, "000000000", null, "Fictional company address", null, null, null,
            "office@example.test", format is "B2" or "B5" ? "NonVAT" : "VAT");
        var buyer = new PartySnapshot("SAMPLE", "Sample customer", null, null, null, "Fictional buyer address", null, null, null, null, null);
        var line = new FiscalDocumentLine { Position = 1, ItemCode = "SAMPLE", Description = "Sample service · 5% commercial line discount", Quantity = 1,
            UnitCode = "EA", UnitPrice = 100m, Gross = 100m, CommercialDiscount = 5m, Total = 95m };
        switch (format)
        {
            case "B1":
                line.VatableSales = 95m;
                line.Vat = 11.40m;
                line.Total += line.Vat;
                break;
            case "B2":
            case "B5":
                line.NonVatSales = 95m;
                break;
            case "B3": line.ExemptSales = 95m; break;
            case "B4": line.ZeroRatedSales = 95m; break;
        }
        List<FiscalDocumentLine> lines = [line];
        if (format == "B5")
            line.Terms = Freeze(new { rule = new { terms = new { subjectToPercentageTax = true } } });
        if (format == "B5" || practicePermit is not null && format == "B1")
        {
            lines.Add(new FiscalDocumentLine { Position = 2, ItemCode = "EXEMPT", Description = "Sample exempt sale", Quantity = 1,
                UnitCode = "EA", UnitPrice = 60m, Gross = 60m, ExemptSales = 60m, Total = 60m });
        }
        if (practicePermit is not null)
        {
            var qualified = lines[^1];
            var reduction = qualified.Gross * .20m - qualified.CommercialDiscount;
            qualified.Description = "Sample statutory discount sale";
            qualified.StatutoryDiscount = qualified.Gross * .20m;
            qualified.CommercialDiscount = 0m;
            qualified.Total -= reduction;
            if (qualified.ExemptSales > 0m) qualified.ExemptSales -= reduction;
            if (qualified.NonVatSales > 0m) qualified.NonVatSales -= reduction;
            if (qualified.ZeroRatedSales > 0m) qualified.ZeroRatedSales -= reduction;
            line.IncomeWithholding = 2m;
        }
        var date = practicePermit?.ValidFrom ?? new DateOnly(2026, 1, 15);
        var number = practicePermit is null ? type == "SalesInvoice" ? "SI-000001" : "CM-000001"
            : practicePermit.Prefix + practicePermit.FirstSerial.ToString("D" + practicePermit.Digits, CultureInfo.InvariantCulture);
        var sample = new FiscalDocument { Type = type, Number = number,
            Date = date, DueDate = practicePermit is null ? date.AddDays(15) : date, ExchangeRate = 1,
            Total = lines.Sum(x => x.Total), AmountDue = lines.Sum(x => x.Total - x.IncomeWithholding), GrossSales = lines.Sum(x => x.Gross),
            VatableSales = line.VatableSales, Vat = line.Vat, ZeroRatedSales = line.ZeroRatedSales,
            ExemptSales = lines.Sum(x => x.ExemptSales), NonVatSales = line.NonVatSales, CommercialDiscount = line.CommercialDiscount,
            StatutoryDiscount = lines.Sum(x => x.StatutoryDiscount), IncomeWithholding = line.IncomeWithholding,
            Lines = lines,
            Snapshot = new FiscalDocumentSnapshot {
                Parties = Freeze(new DocumentParties(seller, buyer, "HQ", "Sample branch", "Fictional location")),
                Header = Freeze(new DocumentHeader(null, type == "CreditMemo" ? "Sample adjustment" : null, null, null, null, null, null, null,
                    null, type == "CreditMemo" ? "SI-SAMPLE" : null, null, null, new { },
                    StatutoryIdentity: practicePermit is null ? null : new("PWD", "PRACTICE-PWD-ID", null),
                    InvoicePermit: practicePermit, SalePayment: practicePermit is null ? null : "Cash"))
            }
        };
        return PdfResult(renderer, sample, layout, type, platformSample);
    }

    private static IResult PdfResult(DocumentPdf renderer, FiscalDocument document, PdfLayout? layout, string type, bool platformSample = false)
    {
        try
        {
            var bytes = layout is null ? renderer.Render(document, true) : platformSample
                ? renderer.RenderPlatformSample(document, layout) : renderer.Render(document, layout, true);
            return Results.File(bytes, "application/pdf", $"{type}-preview.pdf");
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or InvalidDataException or FormatException
            or NotSupportedException or IOException)
        { return ApiSupport.Invalid("layout", "The selected layout could not be rendered. Check the PNG and selected settings."); }
    }

    private static async Task<IResult> Download(Guid subscriber, Guid company, string type, Guid id, bool? inline, HttpContext http, EfiscalDbContext db,
        CancellationToken ct)
    {
        if (type is not ("SalesInvoice" or "CreditMemo") || await Access(subscriber, company, Permission(type, false), http, db, ct, existingRecords: true) is null)
            return TenantAccess.Missing();
        var result = await (from document in db.FiscalDocuments.AsNoTracking()
            join issued in db.IssuedDocumentFiles.AsNoTracking()
                on new { document.SubscriberId, document.CompanyId, document.Id }
                equals new { issued.SubscriberId, issued.CompanyId, Id = issued.DocumentId }
            where document.SubscriberId == subscriber && document.CompanyId == company && document.Id == id && document.Type == type
            select new { document.Number, issued.Content, issued.Sha256 }).SingleOrDefaultAsync(ct);
        if (result is null) return TenantAccess.Missing();
        http.Response.Headers["X-Document-SHA256"] = result.Sha256;
        if (inline == true) http.Response.Headers.ContentDisposition = "inline";
        return Results.File(result.Content, "application/pdf", inline == true ? null : result.Number.Replace('/', '-') + ".pdf");
    }

    private static async Task<IResult> History(Guid subscriber, Guid company, int? page, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        if (await Access(subscriber, company, "Invoice.View", http, db, ct) is not { } scope) return TenantAccess.Missing();
        var kinds = Types.Where(kind => kind != "SalesOrder" && scope.Grant.Grants.Contains(Permission(kind, false))).ToArray();
        var query = from row in Attempts(db, subscriber, company)
            join doc in db.FiscalDocuments.AsNoTracking() on new { row.SubscriberId, row.CompanyId, Id = row.DocumentId }
                equals new { doc.SubscriberId, doc.CompanyId, doc.Id }
            where kinds.Contains(doc.Type)
            select new { document = new { doc.Id, doc.Type, doc.Number }, attempt = row };
        var index = Math.Clamp(page ?? 1, 1, 100_000);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.attempt.At).ThenByDescending(x => x.attempt.Id)
            .Skip((index - 1) * 25).Take(25).ToArrayAsync(ct);
        return Results.Ok(new { page = index, pageSize = 25, total, items });
    }

    private static Task<IResult> Resend(Guid subscriber, Guid company, string type, Guid id, ResendInput input, HttpContext http,
        EfiscalDbContext db, DocumentAssembly assembly, DocumentCommitService service, CancellationToken ct) =>
        Enqueue(subscriber, company, type, id, input, null, "Email", http, db, assembly, service, ct);

    private static Task<IResult> RetryRendering(Guid subscriber, Guid company, string type, Guid id, ResendInput input, HttpContext http,
        EfiscalDbContext db, DocumentAssembly assembly, DocumentCommitService service, CancellationToken ct) =>
        Enqueue(subscriber, company, type, id, input, null, "Render", http, db, assembly, service, ct);

    private static Task<IResult> RetryDelivery(Guid subscriber, Guid company, string type, Guid id, Guid job, HttpContext http,
        EfiscalDbContext db, DocumentAssembly assembly, DocumentCommitService service, CancellationToken ct) =>
        Enqueue(subscriber, company, type, id, new(null, null), job, "Email", http, db, assembly, service, ct);

    private static async Task<IResult> Enqueue(Guid subscriber, Guid company, string type, Guid id, ResendInput input, Guid? retryJob,
        string kind, HttpContext http, EfiscalDbContext db, DocumentAssembly assembly, DocumentCommitService service, CancellationToken ct)
    {
        if (type is not ("SalesInvoice" or "CreditMemo") || await Access(subscriber, company, ResendPermission, http, db, ct) is null)
            return TenantAccess.Missing();
        await using var tx = await db.LockSubscriberAsync(subscriber, ct);
        if (await Access(subscriber, company, ResendPermission, http, db, ct) is not { } scope ||
            !service.LocalFixture(scope.Grant) || !scope.Grant.Grants.Contains(Permission(type, false))) return TenantAccess.Missing();
        var doc = await db.FiscalDocuments.AsNoTracking().Include(x => x.Snapshot)
            .SingleOrDefaultAsync(x => x.SubscriberId == subscriber && x.CompanyId == company && x.Id == id && x.Type == type && x.DevelopmentFixture, ct);
        if (doc is null) return TenantAccess.Missing();
        var messages = db.DocumentOutboxMessages.Where(x => x.SubscriberId == subscriber && x.CompanyId == company && x.DocumentId == id && x.Kind == kind);
        var state = await db.DocumentProcessing.SingleAsync(x => x.SubscriberId == subscriber && x.CompanyId == company && x.DocumentId == id, ct);
        var now = DateTimeOffset.UtcNow;
        try
        {
            DocumentOutboxMessage? job;
            if (retryJob.HasValue)
            {
                job = await messages.SingleOrDefaultAsync(x => x.Id == retryJob, ct);
                if (job is null) return TenantAccess.Missing();
                if (job.State is "Pending" or "Processing") return Results.Accepted(value: new { job.Id, job.State });
                if (job.State is not ("Failed" or "RequiresReview" or "RetryScheduled")) return ApiSupport.Problem(409, "This delivery does not require retry.");
                job.State = "Pending";
                job.AvailableAt = now;
            }
            else
            {
                var key = Key(input.Key);
                var operation = "manual-" + Digest(new { key, actor = http.UserId() });
                job = await messages.SingleOrDefaultAsync(x => x.Operation == operation, ct);
                if (job is not null)
                {
                    Need(string.IsNullOrWhiteSpace(input.Recipient) || job.Recipient?.Equals(input.Recipient.Trim(), StringComparison.OrdinalIgnoreCase) == true,
                        "recipient", "This operation key already identifies another recipient.");
                    return Results.Accepted(value: new { job.Id, job.State });
                }
                if (await messages.AnyAsync(x => x.State == "Pending" || x.State == "Processing" || x.State == "RetryScheduled", ct))
                    return ApiSupport.Problem(409, "This document already has pending work of this type.");
                string? recipient = null;
                if (kind == "Email")
                {
                    Need(state.Rendering == "Ready", "pdf", "Wait until the original PDF is available.");
                    var pinned = Read<DeliveryStamp>(doc.Snapshot.Delivery);
                    recipient = string.IsNullOrWhiteSpace(input.Recipient) ? pinned.Recipient : input.Recipient.Trim();
                    var current = await assembly.Recipients(subscriber, company, doc.CustomerId, ct);
                    Need(recipient is not null && await service.SenderReady(doc, pinned, ct) && service.CanDeliverLocally(recipient) &&
                        (string.Equals(recipient, pinned.Recipient, StringComparison.OrdinalIgnoreCase) || current.Contains(recipient, StringComparer.OrdinalIgnoreCase)),
                        "recipient", "Choose the original address or a current authorized address for this customer.");
                }
                else Need(state.Rendering is "Failed" or "RequiresReview", "pdf", "The original PDF already exists or is queued.");
                job = DocumentCommitService.Job(doc, kind, operation, now, recipient);
                db.DocumentOutboxMessages.Add(job);
            }
            if (kind == "Email") state.ElectronicDelivery = "Queued";
            else { state.Rendering = "Queued"; state.ElectronicDelivery = "PendingPdf"; }
            db.Audit("Documents." + (kind == "Render" ? "PdfRetry" : retryJob.HasValue ? "DeliveryRetry" : "ResendQueued"),
                http.UserId(), subscriber, id);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Accepted(value: new { job.Id, job.State });
        }
        catch (MasterValidation error) { return Invalid(error); }
    }
}

