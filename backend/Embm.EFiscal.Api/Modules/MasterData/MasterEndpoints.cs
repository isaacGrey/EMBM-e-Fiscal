using System.Data;
using System.Text.Json;
using Embm.EFiscal.Api.Infrastructure;
using Embm.EFiscal.Api.Modules.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Embm.EFiscal.Api.Modules.MasterData;

internal record MasterScope(Guid SubscriberId, Guid CompanyId, TenantGrant Grant);

internal static class MasterEndpoints
{
    internal static void MapVendorImport(RouteGroupBuilder onboarding)
    {
        var routes = onboarding.MapGroup("/{subscriber:guid}/companies/{company:guid}/master-import");
        routes.MapGet("/", async (Guid subscriber, Guid company, HttpContext http, EfiscalDbContext db, CancellationToken ct) =>
        {
            if (await TenantEndpoints.VendorCompany(db, http, subscriber, company, ct) is null) return TenantAccess.Missing();
            var history = await db.MasterImportOperations.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company)
                .OrderByDescending(x => x.At).Take(50).Select(x => new { x.Kind, x.Rows, x.At }).ToArrayAsync(ct);
            return Results.Ok(new { kinds = MasterSchema.Definitions.Where(x => x.Import).Select(x => new { x.Key, x.Label }), history });
        });
        routes.MapGet("/{kind}/file", async (Guid subscriber, Guid company, string kind, string format, bool? template, HttpContext http,
            EfiscalDbContext db, CancellationToken ct) =>
        {
            if (Definition(kind) is not { Import: true } definition || template != true ||
                await TenantEndpoints.VendorCompany(db, http, subscriber, company, ct) is null) return TenantAccess.Missing();
            return format is "csv" or "xlsx" ? MasterImport.Download(definition, [], format, true) : ApiSupport.Invalid("format", "Choose CSV or XLSX.");
        });
        routes.MapPost("/{kind}/import/{action}", Import).DisableAntiforgery();
    }

    internal static async Task<bool> CanImport(Guid subscriber, Guid company, MasterDefinition definition, HttpContext http,
        EfiscalDbContext db, CancellationToken ct) =>
        http.User.FindFirst("identity_kind")?.Value == "Vendor"
            ? await TenantEndpoints.VendorCompany(db, http, subscriber, company, ct) is not null
            : await Authorize(subscriber, company, MasterSchema.ImportPermission(definition), http, db, ct) is not null;

    public static void MapMasterData(this WebApplication app)
    {
        var routes = app.MapGroup("/api/workspace/{subscriber:guid}/companies/{company:guid}/master-data")
            .RequireAuthorization("customer").AddEndpointFilter(ApiSupport.Protect).WithTags("Master data");
        routes.MapGet("/", Menu);
        routes.MapGet("/{kind}", List);
        routes.MapGet("/{kind}/lookup", Lookup);
        routes.MapGet("/{kind}/{id:guid}", Detail);
        routes.MapPost("/{kind}", Create);
        routes.MapPut("/{kind}/{id:guid}", Update);
        routes.MapPost("/{kind}/{id:guid}/deactivate", Deactivate);
        routes.MapGet("/{kind}/file", Download);
        routes.MapPost("/{kind}/import/{action}", Import).DisableAntiforgery(); // The route group enforces the SPA antiforgery header.
        routes.MapPost("/calculate", Calculate).WithMetadata(new CompanyActivity.TransientOperation());
        routes.MapPost("/resolve-price", Quote).WithMetadata(new CompanyActivity.TransientOperation());
    }

    internal static async Task<MasterScope?> Authorize(Guid subscriber, Guid company, string permission, HttpContext http,
        EfiscalDbContext db, CancellationToken ct)
    {
        var grant = await TenantAccess.ResolveAsync(db, http, subscriber, permission, ct);
        if (grant is null || !await TenantAccess.Companies(db, subscriber, http.UserId(), grant).AnyAsync(x => x.Id == company, ct)) return null;
        return new(subscriber, company, grant);
    }

    private static MasterDefinition? Definition(string kind) => MasterSchema.Definitions.SingleOrDefault(x => x.Key == kind);

    private static async Task<IResult> Menu(Guid subscriber, Guid company, HttpContext http, EfiscalDbContext db, CancellationToken ct)
    {
        var access = await Authorize(subscriber, company, MasterSchema.View, http, db, ct);
        if (access is null) return TenantAccess.Missing();
        var grants = access.Grant.Grants;
        var visible = MasterSchema.Definitions.Where(d => grants.Contains(d.Read)).Select(d => new
        {
            d.Key, d.Label, fields = d.Fields.Where(field => d.Key != "tax-groups" || field.Key != "treatment"),
            effective = d.Key is "tax-groups" or "discount-groups" or "ewt-codes", canWrite = grants.Contains(d.Write),
            canImport = d.Import && grants.Contains(MasterSchema.ImportPermission(d)), canExport = d.Import && grants.Contains(MasterSchema.Export)
        });
        var development = http.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment();
        var rdos = await db.RdoReferences.AsNoTracking().Where(x => x.Active && (development || !x.DevelopmentFixture))
            .OrderBy(x => x.Code).Select(x => new { x.Code, x.Name }).ToArrayAsync(ct);
        var customFields = (await db.MasterRecords.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company &&
            x.Kind == "custom-fields" && x.Active).ToArrayAsync(ct)).OrderBy(x => x.Data.Num("displayOrder")).ThenBy(x => x.Code)
            .Select(x => ToRow(x, Definition(x.Kind)!));
        var defaults = await FiscalDefaults.Current(db, ct);
        var fiscalChoices = FiscalDefaults.PublishedChoices(defaults).Where(x =>
            grants.Contains(x.Group == "Discount" ? "DiscountGroups.View" : "TaxGroups.View"));
        return Results.Ok(new { definitions = visible, rdos, regulatoryReferences = RegulatoryCatalog.Rules, fiscalChoices,
            lineDiscountPresets = fiscalChoices.Where(x => x.Group == "Discount").Select(x => new
            { x.Id, x.Code, x.Label, x.Rate, x.Treatment, transactionId = FiscalDefaults.LineDiscountId(x), eligibilityCategory = FiscalDefaults.StatutoryPreset(x)?.DiscountCategory }),
            customFields, recordTypes = MasterSchema.RecordTypes, canCalculate = grants.Contains(MasterSchema.Calculate) });
    }

    private static async Task<IResult> List(Guid subscriber, Guid company, string kind, string? q, bool? active, string? filter,
        string? sort, bool? descending, int? page, HttpContext http, EfiscalDbContext db, MasterRegistry registry, CancellationToken ct)
    {
        var definition = Definition(kind);
        if (definition is null || await Authorize(subscriber, company, definition.Read, http, db, ct) is null) return TenantAccess.Missing();
        if (!ApiSupport.Optional(q, 120) || !ApiSupport.Optional(filter, 80)) return ApiSupport.Invalid("q", "Use a shorter search or filter.");
        var query = Search(registry.Scope(subscriber, company).AsNoTracking().Where(x => x.Kind == kind), q, active);
        if (!string.IsNullOrEmpty(filter))
        {
            var field = definition.Fields.FirstOrDefault(f => f.Type == "choice");
            if (field is null || !field.Choices!.Contains(filter)) return ApiSupport.Invalid("filter", "Choose an available filter.");
            var json = JsonSerializer.Serialize(new Dictionary<string, string> { [field.Key] = filter });
            query = query.Where(x => EF.Functions.JsonContains(x.Data, json));
        }
        var number = Math.Clamp(page ?? 1, 1, 100_000);
        var total = await query.CountAsync(ct);
        var rows = await Order(query, sort, descending == true).ThenBy(x => x.Id).Skip((number - 1) * 25).Take(25).ToArrayAsync(ct);
        return Results.Ok(new { items = rows.Select(x => ToRow(x, definition)), total, page = number, pageSize = 25 });
    }

    private static async Task<IResult> Lookup(Guid subscriber, Guid company, string kind, string? q, Guid? include, string? accountType, string? dimensionType,
        HttpContext http, EfiscalDbContext db, MasterRegistry registry, CancellationToken ct)
    {
        var definition = Definition(kind);
        if (definition is null || await Authorize(subscriber, company, definition.Read, http, db, ct) is null) return TenantAccess.Missing();
        if (!ApiSupport.Optional(q, 120)) return ApiSupport.Invalid("q", "Use a shorter search.");
        var query = registry.Scope(subscriber, company).AsNoTracking().Where(x => x.Kind == kind);
        if (kind == "dimensions" && !string.IsNullOrEmpty(dimensionType))
        {
            if (!definition.Fields.Single(field => field.Key == "dimensionType").Choices!.Contains(dimensionType))
                return ApiSupport.Invalid("dimensionType", "Choose an available dimension type.");
            var dimension = JsonSerializer.Serialize(new { dimensionType });
            query = query.Where(x => EF.Functions.JsonContains(x.Data, dimension));
        }
        if (kind == "accounts" && !string.IsNullOrEmpty(accountType))
        {
            var types = accountType.Split(',');
            if (types.Length > 2 || types.Any(type => type is not ("Asset" or "Liability" or "Revenue" or "Expense" or "Equity")))
                return ApiSupport.Invalid("accountType", "Choose an available account classification.");
            var first = JsonSerializer.Serialize(new { accountType = types[0] });
            var second = types.Length == 2 ? JsonSerializer.Serialize(new { accountType = types[1] }) : first;
            query = query.Where(x => EF.Functions.JsonContains(x.Data, first) || EF.Functions.JsonContains(x.Data, second));
        }
        var items = await Search(query, q, true).OrderBy(x => x.Code).Take(50).Select(x => new { x.Id, x.Code, x.Name, x.Active, x.Data }).ToListAsync(ct);
        if (include is Guid selected && items.All(x => x.Id != selected))
        {
            var existing = await query.Where(x => x.Id == selected).Select(x => new { x.Id, x.Code, x.Name, x.Active, x.Data }).SingleOrDefaultAsync(ct);
            if (existing is not null) items.Insert(0, existing);
        }
        if (kind == "tax-groups") return Results.Ok(items.Select(x => new { x.Id, x.Code, x.Name, x.Active, classification = x.Data.Str("classification") }));
        return Results.Ok(items.Select(x => new { x.Id, x.Code, x.Name, x.Active }));
    }

    private static async Task<IResult> Detail(Guid subscriber, Guid company, string kind, Guid id, HttpContext http, EfiscalDbContext db,
        MasterRegistry registry, CancellationToken ct)
    {
        var definition = Definition(kind);
        if (definition is null || await Authorize(subscriber, company, definition.Read, http, db, ct) is null) return TenantAccess.Missing();
        var row = await registry.Scope(subscriber, company).AsNoTracking().SingleOrDefaultAsync(x => x.Kind == kind && x.Id == id, ct);
        if (row is null) return TenantAccess.Missing();
        var history = await db.MasterRevisions.AsNoTracking().Where(x => x.SubscriberId == subscriber && x.CompanyId == company && x.RecordId == id)
            .OrderByDescending(x => x.Revision).Take(100).ToArrayAsync(ct);
        return Results.Ok(new { record = ToRow(row, definition), history = history.Select(x => new { x.Revision, x.Name, x.Active,
            x.EffectiveFrom, x.EffectiveThrough, x.ActorId, x.At, x.Action, data = MasterRegistry.SafeData(x.Data) }) });
    }

    private static Task<IResult> Create(Guid subscriber, Guid company, string kind, MasterInput input, HttpContext http,
        EfiscalDbContext db, MasterRegistry registry, CancellationToken ct) =>
        Write(subscriber, company, kind, null, input, http, db, registry, ct);

    private static Task<IResult> Update(Guid subscriber, Guid company, string kind, Guid id, MasterInput input, HttpContext http,
        EfiscalDbContext db, MasterRegistry registry, CancellationToken ct) =>
        Write(subscriber, company, kind, id, input, http, db, registry, ct);

    private sealed record Deactivation(int Revision);

    private static Task<IResult> Deactivate(Guid subscriber, Guid company, string kind, Guid id, Deactivation input, HttpContext http,
        EfiscalDbContext db, MasterRegistry registry, CancellationToken ct) =>
        Write(subscriber, company, kind, id, new(null, null, false, input.Revision, null), http, db, registry, ct, deactivate: true);

    private static async Task<IResult> Write(Guid subscriber, Guid company, string kind, Guid? id, MasterInput input, HttpContext http,
        EfiscalDbContext db, MasterRegistry registry, CancellationToken ct, bool deactivate = false)
    {
        var definition = Definition(kind);
        if (definition is null || await Authorize(subscriber, company, definition.Write, http, db, ct) is null) return TenantAccess.Missing();
        await using var transaction = await db.LockSubscriberAsync(subscriber, ct);
        if (await Authorize(subscriber, company, definition.Write, http, db, ct) is null) return TenantAccess.Missing();
        var record = id is null ? null : await registry.Scope(subscriber, company).SingleOrDefaultAsync(x => x.Kind == kind && x.Id == id, ct);
        if (id is not null && record is null) return TenantAccess.Missing();
        if (deactivate && record is not null)
        {
            if (record.Revision != input.Revision) return ApiSupport.Problem(409, "The record has changed. Reload it before deleting.");
            if (!record.Active) return Results.Ok(ToRow(record, definition));
            input = input with { Code = record.Code, Name = record.Name, Data = record.Data.Deserialize<Dictionary<string, JsonElement>>() };
        }
        try
        {
            var action = record is null ? "Created" : record.Active != input.Active ? input.Active ? "Activated" : "Deactivated" : "Updated";
            var saved = await registry.Write(subscriber, company, http.UserId(), definition, input, record,
                http.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment(), action, ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return record is null ? Results.Created($"/api/workspace/{subscriber}/companies/{company}/master-data/{kind}/{saved.Id}", ToRow(saved, definition))
                : Results.Ok(ToRow(saved, definition));
        }
        catch (MasterValidation error) { return Invalid(error); }
        catch (DbUpdateException error) when (ApiSupport.IsUniqueViolation(error))
        { return ApiSupport.Problem(409, "A conflicting master-data record already exists."); }
    }

    private static async Task<IResult> Download(Guid subscriber, Guid company, string kind, string? format, bool? template, HttpContext http,
        EfiscalDbContext db, MasterRegistry registry, CancellationToken ct)
    {
        var definition = Definition(kind);
        if (definition is not { Import: true } || await Authorize(subscriber, company, definition.Read, http, db, ct) is not { } access)
            return TenantAccess.Missing();
        var grant = template == true ? MasterSchema.ImportPermission(definition) : MasterSchema.Export;
        if (!access.Grant.Grants.Contains(grant)) return TenantAccess.Missing();
        if (format is not ("csv" or "xlsx")) return ApiSupport.Invalid("format", "Choose CSV or XLSX.");
        var rows = template == true ? [] : await registry.Scope(subscriber, company).AsNoTracking()
            .Where(x => x.Kind == kind).OrderBy(x => x.Code).Take(MasterImport.MaxRecords + 1).ToArrayAsync(ct);
        if (rows.Length > MasterImport.MaxRecords) return ApiSupport.Invalid("export", "This export exceeds the 1,000 record limit.");
        return MasterImport.Download(definition, rows, format, template == true);
    }

    private static async Task<IResult> Import(Guid subscriber, Guid company, string kind, string action, HttpContext http,
        EfiscalDbContext db, MasterImport handler, CancellationToken ct)
    {
        var definition = Definition(kind);
        if (definition is not { Import: true } || action is not ("preview" or "confirm" or "errors") ||
            !await CanImport(subscriber, company, definition, http, db, ct)) return TenantAccess.Missing();
        if (!http.Request.HasFormContentType || http.Request.ContentLength is > MasterImport.MaxFileBytes + 32768)
            return ApiSupport.Invalid("file", "Upload one CSV or XLSX file, up to 2 MB.");
        try
        {
            var form = await http.Request.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (file is null || form.Files.Count != 1 || file.Length is <= 0 or > MasterImport.MaxFileBytes)
                return ApiSupport.Invalid("file", "Upload one CSV or XLSX file, up to 2 MB.");
            return await handler.Handle(subscriber, company, definition, action, file, form["previewToken"].ToString(), http, ct);
        }
        catch (MasterValidation error) { return Invalid(error); }
        catch (InvalidDataException) { return ApiSupport.Invalid("file", "The file is invalid or exceeds the spreadsheet limits."); }
        catch (DbUpdateException error) when (ApiSupport.IsUniqueViolation(error))
        { return ApiSupport.Problem(409, "A conflicting master-data record already exists."); }
    }

    private static Task<IResult> Calculate(Guid subscriber, Guid company, PreviewInput input, HttpContext http,
        EfiscalDbContext db, FinancialPreview service, CancellationToken ct) =>
        Preview(subscriber, company, http, db, () => service.Calculate(subscriber, company, input, ct), ct);

    private static Task<IResult> Quote(Guid subscriber, Guid company, PriceInput input, HttpContext http,
        EfiscalDbContext db, FinancialPreview service, CancellationToken ct) =>
        Preview(subscriber, company, http, db, () => service.Quote(subscriber, company, input, ct), ct);

    private static async Task<IResult> Preview(Guid subscriber, Guid company, HttpContext http, EfiscalDbContext db,
        Func<Task<object>> execute, CancellationToken ct)
    {
        if (await Authorize(subscriber, company, MasterSchema.Calculate, http, db, ct) is null) return TenantAccess.Missing();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", ct);
        if (await Authorize(subscriber, company, MasterSchema.Calculate, http, db, ct) is null) return TenantAccess.Missing();
        try { return Results.Ok(await execute()); }
        catch (MasterValidation error) { return Invalid(error); }
        catch (OverflowException) { return ApiSupport.Invalid("amount", "The financial inputs exceed supported decimal limits."); }
    }

    private static IResult Invalid(MasterValidation error) =>
        error.Errors is { } errors ? Results.ValidationProblem(errors) :
        error.Field == "revision" ? ApiSupport.Problem(409, error.Message) : ApiSupport.Invalid(error.Field, error.Message);

    private static object ToRow(MasterRecord x, MasterDefinition definition) => new { x.Id, x.Code, x.Name, x.Active, x.Revision, x.UpdatedAt,
        data = MasterRegistry.SafeData(x.Data),
        verificationStatus = definition.Key is "tax-groups" or "discount-groups" ? RegulatoryCatalog.Status(definition.Key, x.Data) : null };

    private static IQueryable<MasterRecord> Search(IQueryable<MasterRecord> query, string? search, bool? active)
    {
        if (active.HasValue) query = query.Where(x => x.Active == active);
        if (string.IsNullOrWhiteSpace(search)) return query;
        var q = search.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
        return query.Where(x => EF.Functions.ILike(x.Code, $"%{q}%", @"\") || EF.Functions.ILike(x.Name, $"%{q}%", @"\"));
    }

    private static IOrderedQueryable<MasterRecord> Order(IQueryable<MasterRecord> query, string? sort, bool descending) => (sort, descending) switch
    {
        ("name", true) => query.OrderByDescending(x => x.Name),
        ("name", false) => query.OrderBy(x => x.Name),
        ("active", true) => query.OrderByDescending(x => x.Active).ThenBy(x => x.Code),
        ("active", false) => query.OrderBy(x => x.Active).ThenBy(x => x.Code),
        ("updatedAt", true) => query.OrderByDescending(x => x.UpdatedAt),
        ("updatedAt", false) => query.OrderBy(x => x.UpdatedAt),
        (_, true) => query.OrderByDescending(x => x.Code),
        _ => query.OrderBy(x => x.Code)
    };
}

