using System.Text.RegularExpressions;
using Magntre.Ledger.Persistence;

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
