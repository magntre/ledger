namespace Magntre.Ledger.Server;

internal static class OperatorDocs
{
    public const string BaseUrl = "https://magntre.github.io/ledger/operations/";

    public const string SetupPage = "postgres-setup";

    public const string ServeSetupPage = "serve-setup";

    public static string SetupUrl => $"{BaseUrl}{SetupPage}/";

    public static string ServeSetupUrl => $"{BaseUrl}{ServeSetupPage}/";
}
