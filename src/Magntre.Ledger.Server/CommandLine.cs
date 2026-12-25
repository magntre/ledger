using Magntre.Ledger.Persistence;

namespace Magntre.Ledger.Server;

internal static class CommandLine
{
    public const int Done = 0;
    public const int Failed = 1;
    public const int Usage = 2;
    public const int Refused = 3;
    public const int Busy = 4;
    public const int Unchecked = 5;

    public static async Task<int> RunAsync(
        string[] args,
        IReadOnlyDictionary<string, string?> environment,
        string? tlsRefusal,
        TextWriter output,
        TextWriter error,
        Func<MigrationRequest, CancellationToken, Task<MigrationResult>> migrate,
        Func<SchemaLockRequest, CancellationToken, Task<SchemaLockResult>> check,
        Func<ServeSettings, CancellationToken, Task<int>> serve,
        Func<StatusRequest, CancellationToken, Task<StatusResult>> status,
        CancellationToken cancellationToken)
    {
        var commands = new Dictionary<string, Command>(StringComparer.Ordinal)
        {
            ["migrate"] = new(() => HelpPages.Migrate, () => MigrateAsync(environment, error, migrate, cancellationToken)),
            ["check"] = new(() => HelpPages.Check, () => CheckAsync(environment, error, check, cancellationToken)),
            ["serve"] = new(() => HelpPages.Serve, () => ServeAsync(environment, error, check, serve, cancellationToken)),
            ["status"] = new(() => HelpPages.Status, () => StatusAsync(environment, output, error, status, cancellationToken)),
        };

        if (args is ["help" or "--help" or "-h"])
        {
            output.WriteLine(HelpPages.Top);
            return Done;
        }

        if (args is [var named, "--help" or "-h"] && commands.TryGetValue(named, out var documented))
        {
            output.WriteLine(documented.Page());
            return Done;
        }

        if (args is not [var name] || !commands.TryGetValue(name, out var command))
        {
            error.WriteLine(HelpPages.Usage);
            return Usage;
        }

        if (tlsRefusal is not null)
        {
            error.WriteLine(tlsRefusal);
            return Refused;
        }

        return await command.Run();
    }

    private static async Task<int> MigrateAsync(
        IReadOnlyDictionary<string, string?> environment,
        TextWriter error,
        Func<MigrationRequest, CancellationToken, Task<MigrationResult>> migrate,
        CancellationToken cancellationToken)
    {
        if (!InsecureOverride.TryRead(environment, out var allowInsecure, out var problem)
            || !MigrationRequest.TryParse(
                environment.GetValueOrDefault(MigrationRequest.ConnectionVariable),
                environment.GetValueOrDefault(MigrationRequest.StatementTimeoutVariable),
                allowInsecure,
                out var request,
                out problem))
        {
            error.WriteLine(problem);
            return Usage;
        }

        if (!request.VerifiesServer)
        {
            error.WriteLine(InsecureOverride.Warning);
        }

        var result = await migrate(request, cancellationToken);
        if (result.Outcome != MigrationOutcome.Done)
        {
            error.WriteLine(result.Message);
        }

        return result.Outcome switch
        {
            MigrationOutcome.Done => Done,
            MigrationOutcome.Refused => Refused,
            MigrationOutcome.Busy => Busy,
            MigrationOutcome.Failed => Failed,
            _ => throw new InvalidOperationException($"No exit code for {result.Outcome}."),
        };
    }

    private static async Task<int> CheckAsync(
        IReadOnlyDictionary<string, string?> environment,
        TextWriter error,
        Func<SchemaLockRequest, CancellationToken, Task<SchemaLockResult>> check,
        CancellationToken cancellationToken)
    {
        if (HoldsMigrationVariables(environment, error))
        {
            return Refused;
        }

        if (!InsecureOverride.TryRead(environment, out var allowInsecure, out var problem)
            || !SchemaLockRequest.TryParse(environment.GetValueOrDefault(SchemaLockRequest.ConnectionVariable), allowInsecure, out var request, out problem))
        {
            error.WriteLine(problem);
            return Usage;
        }

        if (!request.VerifiesServer)
        {
            error.WriteLine(InsecureOverride.Warning);
        }

        return await CheckDatabaseAsync(request, error, check, cancellationToken);
    }

    private static async Task<int> ServeAsync(
        IReadOnlyDictionary<string, string?> environment,
        TextWriter error,
        Func<SchemaLockRequest, CancellationToken, Task<SchemaLockResult>> check,
        Func<ServeSettings, CancellationToken, Task<int>> serve,
        CancellationToken cancellationToken)
    {
        if (HoldsMigrationVariables(environment, error))
        {
            return Refused;
        }

        if (!InsecureOverride.TryRead(environment, out var allowInsecure, out var problem))
        {
            error.WriteLine(problem);
            return Usage;
        }

        if (!ServeSettings.TryLoad(environment, allowInsecure, out var settings, out var code, out problem))
        {
            error.WriteLine(problem);
            return code;
        }

        if (!settings.Database.VerifiesServer)
        {
            error.WriteLine(InsecureOverride.Warning);
        }

        var checkedCode = await CheckDatabaseAsync(settings.Database, error, check, cancellationToken);
        return checkedCode == Done ? await serve(settings, cancellationToken) : checkedCode;
    }

    private static async Task<int> StatusAsync(
        IReadOnlyDictionary<string, string?> environment,
        TextWriter output,
        TextWriter error,
        Func<StatusRequest, CancellationToken, Task<StatusResult>> status,
        CancellationToken cancellationToken)
    {
        if (!ServeSettings.TryLoadStatus(environment, out var request, out var problem))
        {
            error.WriteLine(problem);
            return Usage;
        }

        var result = await status(request, cancellationToken);
        (result.Serving ? output : error).WriteLine(result.Message);
        return result.Serving ? Done : Failed;
    }

    private static bool HoldsMigrationVariables(IReadOnlyDictionary<string, string?> environment, TextWriter error)
    {
        var migrationVariables = environment
            .Where(entry => entry.Key.StartsWith(MigrationRequest.VariablePrefix, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(entry.Value))
            .Select(entry => entry.Key)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (migrationVariables.Count == 0)
        {
            return false;
        }

        error.WriteLine($"refused (environment): migration variables are set in this environment ({string.Join(", ", migrationVariables)}). The server never holds the migration credential: remove these variables from the server's environment.");
        return true;
    }

    private static async Task<int> CheckDatabaseAsync(
        SchemaLockRequest request,
        TextWriter error,
        Func<SchemaLockRequest, CancellationToken, Task<SchemaLockResult>> check,
        CancellationToken cancellationToken)
    {
        var result = await check(request, cancellationToken);
        if (result.Outcome != SchemaLockOutcome.Passed)
        {
            error.WriteLine(result.Message);
        }

        return result.Outcome switch
        {
            SchemaLockOutcome.Passed => Done,
            SchemaLockOutcome.Refused => Refused,
            SchemaLockOutcome.Failed => Unchecked,
            _ => throw new InvalidOperationException($"No exit code for {result.Outcome}."),
        };
    }

    private sealed record Command(Func<string> Page, Func<Task<int>> Run);
}
