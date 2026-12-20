using Magntre.Core.Persistence;

namespace Magntre.Core.Server;

internal static class CommandLine
{
    public const int Done = 0;
    public const int Failed = 1;
    public const int Usage = 2;
    public const int Refused = 3;
    public const int Busy = 4;
    public const int Unchecked = 5;

    private const string UsageText = $"""
        usage: Magntre.Core.Server migrate
               Magntre.Core.Server check

        migrate applies the pending schema migrations as the migration role and exits.
        check is the server's start-up check, run on its own: it confirms that the server's role is as required,
        that the migrations in the database are exactly the ones in this build, and that row-level security
        and the tenant policy are in place on every table. It changes nothing.

        environment:
          {MigrationRequest.ConnectionVariable}         migrate: connection string of the migration role, without a password;
                                                TLS with certificate verification (SSL Mode=VerifyFull) is the default unless it sets SSL Mode;
                                                the password comes from a password file (PGPASSFILE, or the default pgpass location)
          {MigrationRequest.StatementTimeoutVariable}   migrate: optional, seconds, default 3600
          {SchemaLockRequest.ConnectionVariable}           check: connection string of the server role, with the same rules;
                                                check refuses to run while any {MigrationRequest.VariablePrefix}* variable is set and not blank

        Ctrl-C, SIGTERM or SIGHUP stops cleanly (exit 1 for migrate, 5 for check); a second one ends the process at once with the system's signal status,
        and the server may keep running the current statement until it finishes or the statement timeout stops it.

        Progress is logged to standard output; warnings, usage, errors, refusals and the failure text go to standard error.

        exit codes:
          0  done, or nothing to apply; for check, the database fits this build
          1  migrate failed: read the message; after an interrupt, run migrate again
          2  bad usage or configuration
          3  refused: for migrate, the role, or a migration history that does not fit this build
             (ahead of it, or a pending migration that sorts before an applied one);
             for check, the environment, the role, the migration history or the catalog; each reason is one line
             "refused (environment|role|history|catalog): ..."
          4  another migrate is running
          5  check could not be completed: the database is unreachable or could not be read, or check was interrupted
        """;

    public static async Task<int> RunAsync(
        string[] args,
        IReadOnlyDictionary<string, string?> environment,
        TextWriter error,
        Func<MigrationRequest, CancellationToken, Task<MigrationResult>> migrate,
        Func<SchemaLockRequest, CancellationToken, Task<SchemaLockResult>> check,
        CancellationToken cancellationToken)
    {
        var commands = new Dictionary<string, Func<Task<int>>>(StringComparer.Ordinal)
        {
            ["migrate"] = () => MigrateAsync(environment, error, migrate, cancellationToken),
            ["check"] = () => CheckAsync(environment, error, check, cancellationToken),
        };

        if (args is not [var name] || !commands.TryGetValue(name, out var run))
        {
            error.WriteLine(UsageText);
            return Usage;
        }

        return await run();
    }

    private static async Task<int> MigrateAsync(
        IReadOnlyDictionary<string, string?> environment,
        TextWriter error,
        Func<MigrationRequest, CancellationToken, Task<MigrationResult>> migrate,
        CancellationToken cancellationToken)
    {
        if (!MigrationRequest.TryParse(
                environment.GetValueOrDefault(MigrationRequest.ConnectionVariable),
                environment.GetValueOrDefault(MigrationRequest.StatementTimeoutVariable),
                out var request,
                out var problem))
        {
            error.WriteLine(problem);
            return Usage;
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
        var migrationVariables = environment
            .Where(entry => entry.Key.StartsWith(MigrationRequest.VariablePrefix, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(entry.Value))
            .Select(entry => entry.Key)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (migrationVariables.Count > 0)
        {
            error.WriteLine($"refused (environment): migration variables are set in this environment ({string.Join(", ", migrationVariables)}). The server never holds the migration credential: remove these variables from the server's environment.");
            return Refused;
        }

        if (!SchemaLockRequest.TryParse(environment.GetValueOrDefault(SchemaLockRequest.ConnectionVariable), out var request, out var problem))
        {
            error.WriteLine(problem);
            return Usage;
        }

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
}
