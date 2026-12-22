using System.Diagnostics.CodeAnalysis;

namespace Magntre.Ledger.Server;

internal static class InsecureOverride
{
    public const string Variable = "MAGNTRE_INSECURE_DATABASE_CONNECTION";

    public static string Warning =>
        $"warning: {Variable}=1 is set and this connection does not check the server's certificate and host name, so the database can be impersonated and its traffic read. Use it for a throwaway database only.";

    public static bool TryRead(
        IReadOnlyDictionary<string, string?> environment,
        out bool allowed,
        [NotNullWhen(false)] out string? error)
    {
        var value = environment.GetValueOrDefault(Variable);
        allowed = value == "1";
        error = string.IsNullOrWhiteSpace(value) || allowed
            ? null
            : $"{Variable} must be 1, or unset. Any other value is refused, so that a value meant to switch it off cannot switch it on.";
        return error is null;
    }
}
