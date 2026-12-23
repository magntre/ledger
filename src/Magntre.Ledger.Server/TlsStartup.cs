using System.Runtime.CompilerServices;
using Magntre.Sdk.Tokens;

namespace Magntre.Ledger.Server;

internal static class TlsStartup
{
    public static string? Refusal { get; private set; }

    [ModuleInitializer]
    internal static void Initialize() => Refusal = Attempt(PlatformTls.Load);

    public static string? Attempt(Action load)
    {
        try
        {
            load();
            return null;
        }
        catch (Exception exception)
        {
            var cause = exception.InnerException is { } inner ? $" {inner.Message}" : "";
            return $"refused (environment): the TLS rules could not be applied, so no connection is made: {exception.Message}{cause}";
        }
    }
}
