using System.Text.Json;

namespace Embm.EFiscal.AccountingSuite;

internal static class SuiteReadback
{
    // Provider dates include a midnight time and decimals may have a different scale.
    public static bool Matches(JsonElement expected, JsonElement actual)
    {
        if (expected.ValueKind != actual.ValueKind) return false;
        return expected.ValueKind switch
        {
            JsonValueKind.Object => expected.EnumerateObject().All(field => actual.TryGetProperty(field.Name, out var found) &&
                FieldMatches(field.Name, field.Value, found)),
            JsonValueKind.Array => expected.GetArrayLength() == actual.GetArrayLength() &&
                expected.EnumerateArray().Zip(actual.EnumerateArray()).All(pair => Matches(pair.First, pair.Second)),
            JsonValueKind.Number => expected.TryGetDecimal(out var left) && actual.TryGetDecimal(out var right) && left == right,
            _ => JsonElement.DeepEquals(expected, actual)
        };
    }

    internal static bool FieldMatches(string name, JsonElement expected, JsonElement actual)
    {
        if (expected.ValueKind == JsonValueKind.String && actual.ValueKind == JsonValueKind.String)
        {
            if (name.EndsWith("_Key", StringComparison.Ordinal) ||
                name is "LineID" or "ParentLineID" or "OrderLineID" or "InvoiceLineID" or "ParentDocument")
                return expected.TryGetGuid(out var left) && actual.TryGetGuid(out var right) && left == right;
            if (name is "Date" or "DueDate" or "DeliveryDate")
                return actual.GetString() is { Length: >= 10 } date &&
                    expected.GetString() is { Length: >= 10 } wanted && date[..10] == wanted[..10];
        }
        return Matches(expected, actual);
    }
}
