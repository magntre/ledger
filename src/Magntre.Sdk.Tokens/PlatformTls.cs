using System.Runtime.Versioning;

namespace Magntre.Sdk.Tokens;

[SupportedOSPlatform("linux")]
public static class PlatformTls
{
    private const string Settings = """
        openssl_conf = init

        [init]
        ssl_conf = ssl

        [ssl]
        system_default = defaults

        [defaults]
        Groups = MLKEM1024

        """;

    private static readonly Lazy<bool> Loaded = new(LoadOnce);

    public static void Load() => _ = Loaded.Value;

    internal static void RequireLoaded()
    {
        if (!Loaded.IsValueCreated)
        {
            throw new InvalidOperationException(
                "PlatformTls.Load() has not succeeded. Call it first in the program, before anything uses TLS.");
        }
    }

    internal static void ApplyAndCheck(string settings)
    {
        OpenSslConfiguration.Apply(settings);
        TlsRules.RequireGroup();
    }

    private static bool LoadOnce()
    {
        ApplyAndCheck(Settings);
        return true;
    }
}
