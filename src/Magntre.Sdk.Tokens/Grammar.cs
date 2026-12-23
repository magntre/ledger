using System.Text.RegularExpressions;

namespace Magntre.Sdk.Tokens;

internal static partial class Grammar
{
    public static bool IsIdentity(string? value) =>
        value is { Length: >= 1 and <= 128 } && !value.AsSpan().ContainsAnyExceptInRange('!', '~');

    public static bool IsMethodPath(string? value) => value is not null && MethodPath().IsMatch(value);

    [GeneratedRegex(@"\A/(?:[A-Za-z_][A-Za-z0-9_]*\.)*[A-Za-z_][A-Za-z0-9_]*/[A-Za-z_][A-Za-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex MethodPath();
}
