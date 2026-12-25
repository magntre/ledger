using System.Text.RegularExpressions;
using Magntre.Ledger.Persistence;
using Magntre.Sdk.AspNetCore;

namespace Magntre.Ledger.Server;

internal static partial class HelpPages
{
    public static string Usage => Render("usage", new Dictionary<string, string>());

    public static string Top => Render("top", new Dictionary<string, string>());

    public static string Migrate => Render("migrate", new Dictionary<string, string>
    {
        ["postgres-major"] = LedgerDbContext.SupportedPostgresMajor.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["setup-statements"] = SetupStatements(),
        ["docs-url"] = OperatorDocs.SetupUrl,
        ["insecure-variable"] = InsecureOverride.Variable,
        ["migrator-connection"] = MigrationRequest.ConnectionVariable,
        ["migrator-statement-timeout"] = MigrationRequest.StatementTimeoutVariable,
        ["statement-timeout-default"] = ((int)MigrationRequest.DefaultStatementTimeout.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["exit-codes"] = ExitCodes.Table(ExitCodes.Migrate),
    });

    public static string Check => Render("check", new Dictionary<string, string>
    {
        ["insecure-variable"] = InsecureOverride.Variable,
        ["server-connection"] = SchemaLockRequest.ConnectionVariable,
        ["migrator-prefix"] = MigrationRequest.VariablePrefix,
        ["docs-url"] = OperatorDocs.SetupUrl,
        ["exit-codes"] = ExitCodes.Table(ExitCodes.Check),
    });

    public static string Serve => Render("serve", new Dictionary<string, string>
    {
        ["insecure-variable"] = InsecureOverride.Variable,
        ["server-connection"] = SchemaLockRequest.ConnectionVariable,
        ["migrator-prefix"] = MigrationRequest.VariablePrefix,
        ["docs-url"] = OperatorDocs.ServeSetupUrl,
        ["listen"] = ServeSettings.ListenVariable,
        ["certificate"] = ServeSettings.CertificateVariable,
        ["key"] = ServeSettings.KeyVariable,
        ["server-ca"] = ServeSettings.ServerCaVariable,
        ["caller-ca"] = ServeSettings.CallerCaVariable,
        ["lock-callers"] = ServeSettings.LockCallersVariable,
        ["core-address"] = ServeSettings.CoreAddressVariable,
        ["core-ca"] = ServeSettings.CoreCaVariable,
        ["core-secret-file"] = ServeSettings.CoreSecretFileVariable,
        ["scopes"] = string.Join(", ", LedgerScopes.All.Select(scope => scope.Name)),
        ["core-issuer"] = ServeSettings.CoreIssuerVariable,
        ["target-name"] = ServeSettings.TargetNameVariable,
        ["max-trial-balance-rows"] = ServeSettings.MaxTrialBalanceRowsVariable,
        ["default-trial-balance-rows"] = Number(ReadLimits.DefaultTrialBalanceRows),
        ["largest-trial-balance-rows"] = Number(ReadLimits.LargestTrialBalanceRows),
        ["max-page-size"] = ServeSettings.MaxPageSizeVariable,
        ["default-page-size"] = Number(ReadLimits.DefaultPageSize),
        ["largest-page-size"] = Number(ReadLimits.LargestPageSize),
        ["max-calls"] = ServeSettings.MaxCallsVariable,
        ["max-caller-calls"] = ServeSettings.MaxCallerCallsVariable,
        ["max-tenant-calls"] = ServeSettings.MaxTenantCallsVariable,
        ["default-calls"] = Number(CallBounds.DefaultServer),
        ["default-caller-calls"] = Number(CallBounds.DefaultCaller),
        ["default-tenant-calls"] = Number(CallBounds.DefaultTenant),
        ["largest-calls"] = Number(CallBounds.Largest),
        ["max-connections"] = Number(ServeHost.MaxConnections),
        ["max-streams"] = Number(ServeHost.MaxStreamsPerConnection),
        ["max-header-kib"] = Number(ServeHost.MaxHeaderBytes / 1024),
        ["max-message-kib"] = Number(ServeHost.MaxMessageBytes / 1024),
        ["max-database-connections"] = ServeSettings.MaxDatabaseConnectionsVariable,
        ["default-database-connections"] = Number(ServeHost.DefaultDatabaseConnections),
        ["largest-database-connections"] = Number(ServeHost.LargestDatabaseConnections),
        ["connection-wait-seconds"] = Number((int)ServeHost.DatabaseConnectionWait.TotalSeconds),
        ["idle-seconds"] = Number((int)ServeHost.IdleTimeout.TotalSeconds),
        ["headers-seconds"] = Number((int)ServeHost.HeadersTimeout.TotalSeconds),
        ["handshake-seconds"] = Number((int)PlatformTlsListener.HandshakeTimeout.TotalSeconds),
        ["warning-days"] = Number(CertificateExpiryCheck.WarnWithin.Days),
        ["drain-seconds"] = Number((int)ServeHost.DrainTimeout.TotalSeconds),
        ["exit-codes"] = ExitCodes.Table(ExitCodes.Serve),
    });

    public static string Status => Render("status", new Dictionary<string, string>
    {
        ["listen"] = ServeSettings.ListenVariable,
        ["certificate"] = ServeSettings.CertificateVariable,
        ["deadline-seconds"] = Number((int)StatusProbe.Deadline.TotalSeconds),
        ["docs-url"] = OperatorDocs.ServeSetupUrl,
        ["exit-codes"] = ExitCodes.Table(ExitCodes.Status),
    });

    private static string Number(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string SetupStatements() =>
        string.Join('\n', OperatorSetup.Statements("<database>").Select(statement => $"    {statement};"));

    public static string Fill(string template, IReadOnlyDictionary<string, string> values) =>
        Placeholder().Replace(template, match =>
            values.TryGetValue(match.Groups[1].Value, out var value)
                ? value
                : throw new InvalidOperationException("The help has no value for {{" + match.Groups[1].Value + "}}."));

    private static string Render(string name, IReadOnlyDictionary<string, string> values)
    {
        var resource = $"Help/{name}.txt";
        using var stream = typeof(HelpPages).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The help page {resource} is not part of this build.");
        using var reader = new StreamReader(stream);
        return Fill(reader.ReadToEnd(), values).TrimEnd();
    }

    [GeneratedRegex(@"\{\{([a-z-]+)\}\}")]
    private static partial Regex Placeholder();
}
