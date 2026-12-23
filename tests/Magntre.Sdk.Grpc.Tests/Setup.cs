using System.Runtime.CompilerServices;

namespace Magntre.Sdk.Grpc.Tests;

internal static class Setup
{
    [ModuleInitializer]
    public static void Load() => PlatformTls.Load();
}
