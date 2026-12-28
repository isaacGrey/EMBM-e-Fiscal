using System.Text.Json;
using Embm.EFiscal.Api.Modules.MasterData;

namespace Embm.EFiscal.Api.Modules.Reporting;

internal static class CompanyAuditDescription
{
    internal sealed record Presentation(string Module, string Description, string? RecordType, string? Record);
    internal sealed record Change(string Field, string? Previous, string? Current);

    internal static Presentation Describe(string action, string? endpoint, string? master, string? code, string? name,
        string? documentType, string? number)
    {
        var parts = action.Split('.');
        var module = Humanize(parts[0]);
        var type = documentType is not null ? Humanize(documentType) :
            master is not null ? MasterSchema.Definitions.FirstOrDefault(x => x.Key == master)?.Label switch
            {
                "Customers" => "Customer", "Items and Services" => "Item", "Chart of Accounts" => "Account",
                { } label => label.TrimEnd('s'), _ => null
            } : null;
        var record = number ?? RecordName(code, name);
        var verb = Humanize(parts[^1]);
        if (action.StartsWith("Reports.Exported.", StringComparison.Ordinal))
        {
            var title = parts[^1] == "company-audit" ? "Company Audit Trail" : CompanyReports.ReportTitle(parts[^1]);
            var route = endpoint?.Split('/');
            var dates = route is [_, "reports", _, var from, var through] ? $" for {from} to {through}" : "";
            return new("Reports", "Exported " + title + dates, "Report", title);
        }
        if (action is "UserSignedIn" or "UserSignedOut")
            return new("Account", action == "UserSignedIn" ? "Signed in" : "Signed out", null, null);
        if (action is "PasswordChanged" or "PasswordReset")
            return new("Account security", action == "PasswordChanged" ? "Changed account password" : "Reset account password", "Password", null);
        var setting = action switch
        {
            "CompanyInformationUpdated" => ("Updated company information", "Company profile"),
            "CompanyBrandingUpdated" => ("Updated company logo", "Company branding"),
            "TaxpayerRegistrationUpdated" => ("Updated taxpayer registration", "Taxpayer registration"),
            "BranchCreated" => ("Added branch", "Branch"),
            "BranchUpdated" => ("Updated branch settings", "Branch"),
            "CompanyEmailSettingsSaved" => ("Saved company email settings", "Email settings"),
            "CompanyTemplateCreated" => ("Created email template", "Email template"),
            "CompanyTemplateVersionSaved" => ("Saved email template revision", "Email template"),
            "CompanyTemplateVersionRestored" => ("Restored email template revision", "Email template"),
            "CompanyTemplateDefaultChanged" => ("Changed default email template", "Email template"),
            "Documents.NumberSeriesPublished" => ("Published document numbering revision", "Document numbering"),
            _ => ((string?)null, (string?)null)
        };
        if (setting.Item1 is not null) return new("Settings", setting.Item1, setting.Item2, null);
        if (action == "CompanyTabVisited")
        {
            var section = endpoint?.Split('/').Skip(3).Select(Humanize).ToArray() ?? [];
            return new(section.FirstOrDefault() ?? "Workspace", "Opened " + string.Join(" / ", section), type, record);
        }
        if (action is "CompanyRecordAccessed" or "CompanyActionCompleted")
        {
            var section = endpoint?.Split('/').ElementAtOrDefault(6);
            module = section == "connect" ? "Integrations" : Humanize(section ?? "Company");
            verb = action == "CompanyActionCompleted" ? "Completed action in" : record is null ? "Opened" : "Viewed";
        }
        return new(module, string.Join(' ', new[] { verb, type ?? module, record }.Where(x => !string.IsNullOrEmpty(x))), type, record);
    }

    private static string? RecordName(string? code, string? name) => code is null ? name :
        string.Equals(code, name, StringComparison.OrdinalIgnoreCase) ? code : code + " · " + name;

    private static string Humanize(string value) => System.Text.RegularExpressions.Regex
        .Replace(value.Replace('-', ' '), "([a-z])([A-Z])", "$1 $2") switch
        {
            { Length: > 0 } words => char.ToUpperInvariant(words[0]) + words[1..], _ => value
        };

    internal static Change[] Changes(string? kind, string? priorName, string? currentName, bool? priorActive, bool? currentActive,
        JsonElement? prior, JsonElement? current)
    {
        if (kind is null || priorActive is null || currentActive is null || prior is null || current is null) return [];
        var changes = new List<Change>();
        Add("Name", priorName, currentName);
        Add("Active", priorActive.ToString(), currentActive.ToString());
        var fields = MasterSchema.Definitions.First(x => x.Key == kind).Fields;
        foreach (var field in fields.Where(field => field.Type is "choice" or "boolean" or "decimal" or "integer" or "date"))
            Add(field.Label, Scalar(prior.Value, field.Key), Scalar(current.Value, field.Key));
        return changes.ToArray();

        void Add(string label, string? oldValue, string? newValue)
        {
            if (!string.Equals(oldValue, newValue, StringComparison.Ordinal)) changes.Add(new(label, oldValue, newValue));
        }
    }

    private static string? Scalar(JsonElement row, string key) => row.TryGetProperty(key, out var value) &&
        value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False ? value.ToString() : null;

    internal static IResult Excel(JsonElement items, int? page)
    {
        List<string[]> rows = [["Time (Manila)", "User", "Action", "Module", "Record type", "Record", "Company", "Branch", "Result",
            "Previous values", "New values"]];
        foreach (var item in items.EnumerateArray())
        {
            string Read(string name) => Scalar(item, name) ?? "";
            string Values(string name) => string.Join("\n", item.GetProperty("changes").EnumerateArray()
                .Select(change => Scalar(change, "field") + " = " + (Scalar(change, name) ?? "—")));
            var at = item.GetProperty("at").GetDateTimeOffset().ToOffset(TimeSpan.FromHours(8));
            rows.Add([at.ToString("yyyy-MM-dd HH:mm:ss zzz", System.Globalization.CultureInfo.InvariantCulture), Read("actor"), Read("description"),
                Read("module"), Read("recordType"), Read("record"), Read("company"), Read("branch"), Read("result"),
                Values("previous"), Values("current")]);
        }
        return Results.File(MasterSpreadsheet.Write(rows, "xlsx", "Company Audit Trail"), MasterSpreadsheet.ExcelMediaType,
            page.HasValue ? $"efiscal-company-audit-page-{page}.xlsx" : "efiscal-company-audit.xlsx");
    }
}
