using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace Magntre.Sdk.Tokens;

[SupportedOSPlatform("linux")]
internal static partial class OpenSslConfiguration
{
    private const string Crypto = "crypto";
    private const string Ssl = "ssl";
    private const ulong LoadSystemConfiguration = 0x40;

    static OpenSslConfiguration() =>
        NativeLibrary.SetDllImportResolver(typeof(OpenSslConfiguration).Assembly, Resolve);

    public static void Apply(string settings)
    {
        Require(InitializeSsl(LoadSystemConfiguration, 0) == 1, "OPENSSL_init_ssl");
        var text = Marshal.StringToCoTaskMemUTF8(settings);
        var source = NewMemorySource(text, -1);
        var configuration = NewConfiguration(0);
        try
        {
            Require(source != 0, "BIO_new_mem_buf");
            Require(configuration != 0, "NCONF_new");
            Require(Read(configuration, source, out _) == 1, "NCONF_load_bio");
            Require(LoadModules(configuration, 0, 0) == 1, "CONF_modules_load");
        }
        finally
        {
            FreeConfiguration(configuration);
            _ = FreeSource(source);
            Marshal.FreeCoTaskMem(text);
        }
    }

    private static void Require(bool succeeded, string function)
    {
        if (!succeeded)
        {
            throw new InvalidOperationException($"OpenSSL did not take the TLS settings: {function} failed.");
        }
    }

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath) =>
        name is Crypto or Ssl
            ? NativeLibrary.Load($"lib{name}.so.{SafeEvpPKeyHandle.OpenSslVersion >> 28}")
            : 0;

    [LibraryImport(Ssl, EntryPoint = "OPENSSL_init_ssl")]
    private static partial int InitializeSsl(ulong options, nint settings);

    [LibraryImport(Crypto, EntryPoint = "BIO_new_mem_buf")]
    private static partial nint NewMemorySource(nint buffer, int length);

    [LibraryImport(Crypto, EntryPoint = "BIO_free")]
    private static partial int FreeSource(nint source);

    [LibraryImport(Crypto, EntryPoint = "NCONF_new")]
    private static partial nint NewConfiguration(nint method);

    [LibraryImport(Crypto, EntryPoint = "NCONF_load_bio")]
    private static partial int Read(nint configuration, nint source, out nint errorLine);

    [LibraryImport(Crypto, EntryPoint = "CONF_modules_load")]
    private static partial int LoadModules(nint configuration, nint applicationName, nuint flags);

    [LibraryImport(Crypto, EntryPoint = "NCONF_free")]
    private static partial void FreeConfiguration(nint configuration);
}
