using System.Text.Json;

namespace Magntre.Sdk.Tokens;

internal static class Restrictions
{
    public static string[]? Dimensions(JsonElement only)
    {
        if (only.ValueKind != JsonValueKind.Array || only.GetArrayLength() == 0 || !only.EnumerateArray().All(IsRule))
        {
            return null;
        }

        return [.. only.EnumerateArray()
            .SelectMany(rule => rule.EnumerateObject().Select(dimension => dimension.Name))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }

    private static bool IsRule(JsonElement rule) =>
        rule.ValueKind == JsonValueKind.Object
        && rule.GetPropertyCount() > 0
        && rule.EnumerateObject().All(member => Grammar.IsIdentity(member.Name) && IsMatcher(member.Value));

    private static bool IsMatcher(JsonElement matcher) =>
        matcher.ValueKind == JsonValueKind.Object
        && matcher.GetPropertyCount() > 0
        && matcher.EnumerateObject().All(kind => kind.Name is "equals" or "prefix" && AreValues(kind.Value));

    private static bool AreValues(JsonElement values) =>
        values.ValueKind == JsonValueKind.Array
        && values.GetArrayLength() > 0
        && values.EnumerateArray().All(value =>
            value.ValueKind == JsonValueKind.String && !value.ValueEquals(string.Empty));
}
