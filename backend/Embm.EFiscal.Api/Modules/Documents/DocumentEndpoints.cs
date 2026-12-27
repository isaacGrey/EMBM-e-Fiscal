using System.Data;
using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Billing;
using Embm.EFiscal.Api.Modules.CompanyConfiguration;
using Embm.EFiscal.Api.Modules.Connect;
using Embm.EFiscal.Api.Modules.MasterData;
using Embm.EFiscal.Api.Modules.Reporting;
using Embm.EFiscal.Api.Modules.Tenants;
using Embm.EFiscal.Api.Modules.Reconciliation;
using Microsoft.EntityFrameworkCore;
using static Embm.EFiscal.Api.Modules.Documents.DocumentRules;

namespace Embm.EFiscal.Api.Modules.Documents;

internal record DocumentAccess(Company Company, TenantGrant Grant);
internal static partial class DocumentEndpoints
{
    public const string ExportPermission = "Documents.Export";
    public const string ResendPermission = "Documents.Resend";

    public static void MapDocuments(this WebApplication app)
    {
        var group = app.MapGroup("/api/workspace/{subscriber:guid}/companies/{company:guid}/documents")
            .RequireAuthorization("customer").AddEndpointFilter(ApiSupport.Protect).WithTags("Committed documents");
        group.MapGet("/numbering", Numbering);
        group.MapPost("/numbering/{type}", RejectClientNumbering);
        group.MapGet("/external-order/{key}", ExternalSource).WithMetadata(new CompanyActivity.TransientOperation());
        group.MapGet("/historical-credit/{reference:guid}", HistoricalSource).WithMetadata(new CompanyActivity.TransientOperation());
        if (app.Environment.IsDevelopment())
            group.MapGet("/shopee-refund/{source:guid}/{refund}", ShopeeRefund).WithMetadata(new CompanyActivity.TransientOperation());
        group.MapGet("/commit-result/{key}", RecoverCommit);
        group.MapGet("/{type}/options", Options);
        group.MapGet("/{type}/email-message", EmailMessage).WithMetadata(new CompanyActivity.TransientOperation());
        group.MapGet("/{type}/register", Register);
        group.MapGet("/{type}/customer-sources", CustomerSources).WithMetadata(new CompanyActivity.TransientOperation());
        group.MapGet("/{type}/{id:guid}", Detail);
        group.MapGet("/{type}/{id:guid}/source-lines", SourceLines);
        group.MapPost("/{type}/preview", Preview).WithMetadata(new CompanyActivity.TransientOperation());
        group.MapPost("/{type}/commit", Commit);
        group.MapLineImport();
        CanonicalInvoices.MapCanonicalInvoices(group);
        MapDelivery(group, app.Environment.IsDevelopment());
    }

    internal static async Task<DocumentAccess?> Access(Guid subscriber, Guid company, string permission, HttpContext http,
        EfiscalDbContext db, CancellationToken ct, bool existingRecords = false)
    {
        var grant = await TenantAccess.ResolveAsync(db, http, subscriber, permission, ct, existingRecords);
        if (grant is null) return null;
        var workspace = await TenantAccess.Companies(db, subscriber, http.UserId(), grant).AsNoTracking().SingleOrDefaultAsync(x => x.Id == company, ct);
        return workspace is null ? null : new(workspace, grant);
    }

    private static async Task<IResult> Options(Guid subscriber, Guid company, string type, DateOnly? date, HttpContext http, EfiscalDbContext db,
        DocumentCommitService service, CancellationToken ct)
    {
        if (!Types.Contains(type) || await Access(subscriber, company, Permission(type, false), http, db, ct, existingRecords: true) is not { } scope)
            return TenantAccess.Missing();
        var typeName = TemplateType(type);
        var templates = SalesOrder(type) ? [] : await db.CompanyTemplates.AsNoTracking()
            .Where(x => x.SubscriberId == subscriber && x.CompanyId == company && x.DocumentType == typeName && x.Kind == "email")
            .OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.Kind, x.IsDefault, x.CurrentVersion }).ToArrayAsync(ct);
        var branches = await db.Branches.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company)
            .OrderBy(x => x.Code).Select(x => new { x.Id, x.Code, x.Name, x.RequireClass }).ToArrayAsync(ct);
        var canWrite = scope.Company.ArchivedAt is null && scope.Grant.Subscriber.Status == CommercialStatus.Active &&
            scope.Grant.Grants.Contains(Permission(type, true));
        var canCommit = canWrite && (SalesOrder(type) || service.LocalFixture(scope.Grant) ||
            branches.Length > 0 && service.PlatformManagedIssuance(scope.Grant));
        if (canWrite && !canCommit)
            foreach (var branch in branches)
            {
                if (!await service.CanCommit(type, scope, branch.Id, date, ct)) continue;
                canCommit = true;
                break;
            }
        var billing = canWrite ? await service.MeteredTerms(scope.Grant, type, ct) : null;
        var currencies = canWrite && type != "CreditMemo" ? await db.MasterRecords.AsNoTracking()
            .Where(x => x.SubscriberId == subscriber && x.CompanyId == company && x.Kind == "currencies" && x.Active)
            .OrderBy(x => x.Code).Select(x => new { x.Id, x.Code, x.Name }).ToArrayAsync(ct) : [];
        return Results.Ok(new { canWrite, canCommit,
            canExport = scope.Grant.Grants.Contains(ExportPermission), canResend = scope.Grant.Grants.Contains(ResendPermission),
            development = service.LocalFixture(scope.Grant),
            cwtChoices = type == "SalesInvoice" && canWrite
                ? await InvoiceFiscalDetails.Choices(db, subscriber, company, date ?? Reporting.RegulatoryEligibility.ManilaDate(DateTimeOffset.UtcNow), ct) : [],
            canBuyCredits = scope.Grant.Subscriber.Billing != ConnectionRequests.Manual && scope.Grant.Grants.Contains("Credits.Purchase") &&
                Modules.Billing.BillingCatalog.CheckoutEnabled(http.RequestServices.GetRequiredService<IWebHostEnvironment>(),
                    http.RequestServices.GetRequiredService<IConfiguration>()),
            availableCredits = SalesOrder(type) || !canWrite || billing is not null ? (long?)null : await service.Balance(subscriber, ct),
            billingChargePhp = billing is null ? null : type == "SalesInvoice" ? billing.InvoiceRate : 0m, templates, branches, currencies });
    }

    private static async Task<IResult> Preview(Guid subscriber, Guid company, string type, DocumentInput input, HttpContext http,
        EfiscalDbContext db, DocumentAssembly assembly, DocumentCommitService service, CancellationToken ct)
    {
        if (!Types.Contains(type)) return TenantAccess.Missing();
        return await ReadPreview(subscriber, company, type, input, http, db, async scope =>
        {
            var billing = await service.MeteredTerms(scope.Grant, type, ct);
            return Results.Ok(await DocumentDtos.Preview(
                await assembly.Prepare(scope.Company, http.UserId(), type, input, service.LocalFixture(scope.Grant), ct, scope.Grant.Grants.Contains("DiscountGroups.Manage")),
                input, SalesOrder(type) || billing is not null ? null : await service.Balance(subscriber, ct), billing, service,
                await service.CanCommit(type, scope, input.BranchId, input.Date, ct), ct));
        }, ct);
    }

    private static async Task<IResult> EmailMessage(Guid subscriber, Guid company, string type, Guid? template, HttpContext http,
        EfiscalDbContext db, DocumentSettings settings, CancellationToken ct)
    {
        if (type is not ("SalesInvoice" or "CreditMemo") ||
            await Access(subscriber, company, Permission(type, true), http, db, ct) is null)
            return TenantAccess.Missing();
        try
        {
            var choice = await settings.Email(subscriber, company, type, template, ct);
            return Results.Ok(new { choice.Content.Body, variables = TemplateRules.Fields });
        }
        catch (MasterValidation error) { return Invalid(error); }
    }

    internal static async Task<IResult> ReadPreview(Guid subscriber, Guid company, string type, DocumentInput input, HttpContext http, EfiscalDbContext db,
        Func<DocumentAccess, Task<IResult>> execute, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", ct);
        if (await Access(subscriber, company, Permission(type, true), http, db, ct) is not { } scope ||
            !MayUseSource(input, scope.Grant)) return TenantAccess.Missing();
        try { return await execute(scope); }
        catch (MasterValidation error) { return Invalid(error); }
        catch (OverflowException) { return ApiSupport.Invalid("amount", "The document exceeds supported decimal limits."); }
    }

    internal static bool MayUseSource(DocumentInput input, TenantGrant grant) =>
        (input.HistoricalInvoiceReferenceId is null || grant.Grants.Contains(Coverage.References)) &&
        (input.ShopeeRefund is null || MayUseShopeeRefund(grant));

    internal static bool MayUseShopeeRefund(TenantGrant grant) => grant.Subscriber.DevelopmentFixture &&
        grant.Grants.Contains("Integration.Manage") && grant.Grants.Contains(Permission("SalesInvoice", false)) &&
        grant.Grants.Contains(Permission("CreditMemo", false));

    private static async Task<IResult> ShopeeRefund(Guid subscriber, Guid company, Guid source, string refund, HttpContext http,
        EfiscalDbContext db, ShopeeCreditMemos credits, CancellationToken ct)
    {
        if (await Access(subscriber, company, Permission("CreditMemo", true), http, db, ct) is not { } scope || !MayUseShopeeRefund(scope.Grant))
            return TenantAccess.Missing();
        var review = await credits.Review(subscriber, company, new(source, refund), ct);
        return review is null ? TenantAccess.Missing() : Results.Ok(review);
    }

    private static async Task<IResult> Commit(Guid subscriber, Guid company, string type, CommitInput input, HttpContext http, EfiscalDbContext db,
        DocumentCommitService service, CancellationToken ct)
    {
        if (!Types.Contains(type) || await Access(subscriber, company, Permission(type, true), http, db, ct) is null)
            return TenantAccess.Missing();
        try
        {
            var doc = await service.Commit(subscriber, company, type, input, http, ct);
            return doc is null ? TenantAccess.Missing() : Results.Ok(DocumentDtos.Receipt(doc));
        }
        catch (MasterValidation error) { return Invalid(error); }
        catch (CommercialConflict error) { return ApiSupport.Problem(409, error.Message); }
        catch (CommitmentConflict error) { return ApiSupport.Problem(409, error.Message); }
        catch (OverflowException) { return ApiSupport.Invalid("amount", "The document exceeds supported decimal limits."); }
        catch (DbUpdateException error) when (ApiSupport.IsUniqueViolation(error))
        { return ApiSupport.Problem(409, "The number or operation conflicts with a committed document. Reload the current settings."); }
    }

    private static async Task<IResult> RecoverCommit(Guid subscriber, Guid company, string key, HttpContext http, EfiscalDbContext db,
        DocumentCommitService service, DocumentRelationships documents, CancellationToken ct)
    {
        try { Key(key); }
        catch (MasterValidation error) { return Invalid(error); }
        if (await Access(subscriber, company, Permissions.CompanyView, http, db, ct, existingRecords: true) is null) return TenantAccess.Missing();
        var previous = await service.Prior(subscriber, company, http.UserId(), key, ct);
        if (previous is null) return TenantAccess.Missing();
        var doc = await documents.Scope(subscriber, company).AsNoTracking().SingleAsync(x => x.Id == previous.DocumentId, ct);
        return await Access(subscriber, company, Permission(doc.Type, false), http, db, ct, existingRecords: true) is null
            ? TenantAccess.Missing() : Results.Ok(DocumentDtos.Receipt(doc));
    }

    private static async Task<IResult> Numbering(Guid subscriber, Guid company, HttpContext http, EfiscalDbContext db,
        DocumentSettings settings, CancellationToken ct)
    {
        if (await Access(subscriber, company, Permissions.CompanyManage, http, db, ct, existingRecords: true) is null) return TenantAccess.Missing();
        return await ReadNumbering(subscriber, company, db, settings, ct);
    }

    private static async Task<IResult> ReadNumbering(Guid subscriber, Guid company, EfiscalDbContext db,
        DocumentSettings settings, CancellationToken ct, string? registeredName = null)
    {
        var series = await settings.Series(subscriber, company).AsNoTracking().OrderBy(x => x.Type).ThenByDescending(x => x.Revision).Take(250)
            .Select(x => new { x.Id, x.Type, x.BranchId, x.EffectiveFrom, x.Prefix, x.Digits, x.Revision, x.NextNumber, x.InitialNumber }).ToArrayAsync(ct);
        var branches = await db.Branches.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company)
            .Select(x => new { x.Id, x.Code, x.Name }).ToArrayAsync(ct);
        return Results.Ok(new { series, branches, registeredName });
    }

    private static async Task<IResult> RejectClientNumbering(Guid subscriber, Guid company, string type, HttpContext http,
        EfiscalDbContext db, CancellationToken ct)
    {
        if (!Types.Contains(type) || await Access(subscriber, company, Permissions.CompanyManage, http, db, ct, existingRecords: true) is null)
            return TenantAccess.Missing();
        return ApiSupport.Problem(403, "Only an authorized EMBM vendor can publish document numbering.");
    }

    public static void MapVendorNumbering(RouteGroupBuilder onboarding)
    {
        const string path = "/{subscriber:guid}/companies/{company:guid}/documents/numbering";
        onboarding.MapGet(path, async (Guid subscriber, Guid company, EfiscalDbContext db, DocumentSettings settings,
            IWebHostEnvironment env, CancellationToken ct) =>
            await InvoicePermits.VendorCompany(db, subscriber, company, env, ct) is { } file
                ? await ReadNumbering(file.SubscriberId, file.Id, db, settings, ct, file.RegisteredName)
                : TenantAccess.Missing());
        onboarding.MapPost(path + "/{type}", PublishVendorNumbering);
    }

    private static async Task<IResult> PublishVendorNumbering(Guid subscriber, Guid company, string type, SeriesInput input,
        HttpContext http, EfiscalDbContext db, DocumentSettings settings, IWebHostEnvironment env, CancellationToken ct)
    {
        if (!Types.Contains(type) || await InvoicePermits.VendorCompany(db, subscriber, company, env, ct) is null)
            return TenantAccess.Missing();
        await using var tx = await db.LockSubscriberAsync(subscriber, ct);
        try
        {
            var row = await settings.AddSeries(subscriber, company, http.UserId(), type, input, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { row.Id, row.Revision, row.Prefix, row.EffectiveFrom, row.NextNumber });
        }
        catch (MasterValidation error) { return Invalid(error); }
    }

    private static async Task<IResult> ExternalSource(Guid subscriber, Guid company, string key, Guid? customer, Guid? branch, HttpContext http, EfiscalDbContext db,
        DocumentRelationships documents, DocumentCommitService service, CancellationToken ct)
    {
        if (await Access(subscriber, company, Permission("SalesInvoice", true), http, db, ct) is not { } scope || !service.LocalFixture(scope.Grant))
            return TenantAccess.Missing();
        try
        {
            var order = (await documents.External(subscriber, company, key, ct))!;
            if (customer.HasValue && order.CustomerId != customer || branch.HasValue && order.BranchId.HasValue && order.BranchId != branch)
                return TenantAccess.Missing();
            var used = await documents.AllocatedExternal(subscriber, company, order.Key, ct);
            return Results.Ok(new { order.Key, order.Number, order.Connector, order.Account, order.ExternalCompany, order.RecordId, order.SourceAt, order.CustomerId, order.Currency, order.BranchId, order.FinancialReview, marketplace = order.Marketplace is { } terms ? new { invoiceTotal = Money(terms.InvoiceTotal), settlement = Money(terms.Components.Settlement!.Value), terms.MappingVersion } : null,
                lines = order.Lines.Select(x => new { x.Key, x.ItemId, x.UnitId, quantity = Money(x.Quantity),
                    previouslyInvoiced = Money(x.PreviouslyInvoiced),
                    unitPrice = x.UnitPrice.HasValue ? Money(x.UnitPrice.Value) : null,
                    x.Description, x.VatPricing, x.TaxGroupId, x.HasDiscount,
                    remainingQuantity = Money((x.Quantity * x.Factor - used.GetValueOrDefault(x.Key)) / x.Factor) }), development = true });
        }
        catch (MasterValidation error) { return Invalid(error); }
    }

    private static async Task<IResult> HistoricalSource(Guid subscriber, Guid company, Guid reference, Guid? customer, Guid? branch, HttpContext http, EfiscalDbContext db,
        HistoricalCreditSource historical, DocumentRelationships documents, DocumentCommitService service, CancellationToken ct)
    {
        if (await Access(subscriber, company, Permission("CreditMemo", true), http, db, ct) is not { } scope || !service.LocalFixture(scope.Grant) ||
            !scope.Grant.Grants.Contains(Coverage.References) ||
            await historical.Read(subscriber, company, reference, ct) is not { } original) return TenantAccess.Missing();
        if (customer.HasValue && original.CustomerId != customer || branch.HasValue && original.BranchId.HasValue && original.BranchId != branch)
            return TenantAccess.Missing();
        var prior = await documents.HistoricalCredits(subscriber, company, original, ct);
        var line = original.Line;
        return Results.Ok(new { key = reference, original.Number, connector = "Development accounting", original.CustomerId,
            original.BranchId, currency = "PHP", original.Date, original.ExternalCompany, original.Account, original.RecordId,
            lines = new[] { new { key = original.LineKey, line.ItemId, line.UnitId, quantity = Money(line.Quantity),
                line.ItemCode, line.UnitCode, line.Description, unitPrice = Money(line.UnitPrice), vatPricing = "Exclusive",
                vatCode = line.Terms.Str("taxCode"), discount = Money(line.CommercialDiscount),
                remainingQuantity = Money(line.Quantity - prior.Sum(x => x.Quantity)), remainingAmount = Money(line.Total - prior.Sum(x => x.Total)) } } });
    }

    private static async Task<IResult> SourceLines(Guid subscriber, Guid company, string type, Guid id, Guid? customer, Guid? branch, HttpContext http,
        EfiscalDbContext db, DocumentRelationships documents, CancellationToken ct)
    {
        if (type is not ("SalesInvoice" or "SalesOrder") || await Access(subscriber, company, Permission(type, false), http, db, ct, existingRecords: true) is null)
            return TenantAccess.Missing();
        try
        {
            var doc = (await documents.Source(subscriber, company, id, type, ct))!;
            if (customer.HasValue && doc.CustomerId != customer || branch.HasValue && doc.BranchId != branch)
                return TenantAccess.Missing();
            var used = await documents.Allocated(subscriber, company, doc.Lines.Select(x => x.Id).ToArray(), ct);
            var header = Read<DocumentHeader>(doc.Snapshot.Header);
            var invoiceDefaults = type == "SalesOrder" ? new
            {
                creditableVatWithholding = header.FixedWithholding?.CreditableVatWithholding == true,
                paymentTermId = header.PaymentTerm is JsonElement paymentTerm ? paymentTerm.Ref("id") : null,
                header.Remarks, header.Salesperson, header.PurchaseOrderReference, header.ExternalReference
            } : null;
            var orderWithholding = type == "SalesOrder" ? header.FixedWithholding?.Lines.ToDictionary(line => line.Position) : null;
            return Results.Ok(new { document = DocumentDtos.Receipt(doc), doc.PartialFulfillment, reference = SourceReference(doc), @class = header.Class,
                invoiceDefaults, lines = doc.Lines.OrderBy(x => x.Position).Select(x =>
            {
                var allocations = used.GetValueOrDefault(x.Id);
                var quantity = type == "SalesOrder" ? allocations.Quantity / x.BaseFactor : allocations.Quantity;
                var hasTaxRule = x.Terms.ValueKind == JsonValueKind.Object && x.Terms.TryGetProperty("rule", out _);
                var taxRule = hasTaxRule ? x.Terms.GetProperty("rule") : default;
                var builtIn = hasTaxRule && taxRule.TryGetProperty("terms", out var taxTerms) && taxTerms.Flag("builtIn");
                var discounts = x.Terms.Array("discounts").Where(discount => discount.Str("scope") == "Line" && discount.TryGetProperty("rule", out _))
                    .Select(discount => discount.GetProperty("rule")).ToArray();
                var manual = discounts.FirstOrDefault(rule => rule.Str("code") == "REGULAR" && rule.Ref("id") == Guid.Empty);
                var manualTerms = manual.ValueKind == JsonValueKind.Object ? manual.GetProperty("terms") : default;
                return new { x.Id, x.ItemId, x.ItemCode, x.Description, x.UnitId, x.UnitCode, quantity = Money(x.Quantity),
                    usedQuantity = Money(quantity), remainingQuantity = Money(x.Quantity - quantity), total = Money(x.Total),
                    usedAmount = Money(allocations.Amount), remainingAmount = Money(type == "SalesInvoice" ? x.Total - allocations.Amount :
                        FinancialMath.Round(x.Total * Math.Max(0, x.Quantity - quantity) / x.Quantity, doc.Precision)),
                    eligibleForCredit = x.StatutoryDiscount == 0,
                    vatPricing = x.Terms.ValueKind == JsonValueKind.Object && x.Terms.TryGetProperty("inclusive", out var inclusive)
                        ? inclusive.GetBoolean() ? "Inclusive" : "Exclusive" : null,
                    vatCode = hasTaxRule ? taxRule.Str("code") : x.Terms.Str("taxCode"),
                    vatCodeSelection = builtIn ? taxRule.Str("code") : null,
                    vatBasis = builtIn ? taxRule.GetProperty("terms").Str("vatBasis") : null,
                    discount = Money(x.CommercialDiscount + x.StatutoryDiscount),
                    incomeWithholding = Money(x.IncomeWithholding), vatWithholding = Money(x.VatWithholding),
                    whtRate = orderWithholding?.GetValueOrDefault(x.Position)?.WhtRate,
                    unitPrice = Money(x.UnitPrice),
                    taxGroupId = type == "SalesOrder" && !builtIn ? taxRule.Ref("id") : null,
                    manualDiscount = type == "SalesOrder" && manualTerms.ValueKind == JsonValueKind.Object
                        ? new ManualLineDiscount(manualTerms.Str("method"), manualTerms.Str("amount")) : null,
                    lineDiscountIds = type == "SalesOrder" ? discounts.Select(discount => discount.Ref("id"))
                        .OfType<Guid>().Where(id => id != Guid.Empty).Distinct().ToArray() : null };
            }) });
        }
        catch (MasterValidation) { return TenantAccess.Missing(); }
    }

    private static IResult Invalid(MasterValidation error) =>
        error.Errors is { } errors ? Results.ValidationProblem(errors) :
        error.Field == "revision" ? ApiSupport.Problem(409, error.Message) : ApiSupport.Invalid(error.Field, error.Message);
}

