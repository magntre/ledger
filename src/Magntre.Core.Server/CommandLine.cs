using Magntre.Core.Persistence;

namespace Magntre.Core.Server;

internal static class CommandLine
{
    public const int Done = 0;
    public const int Failed = 1;
    public const int Usage = 2;
    public const int Refused = 3;
    public const int Busy = 4;

    private const string UsageText = $"""
        usage: Magntre.Core.Server migrate

        environment:
          {MigrationRequest.ConnectionVariable}         connection string of the migration role, without a password;
                                                TLS with certificate verification (SSL Mode=VerifyFull) is the default unless it sets SSL Mode;
                                                the password comes from a password file (PGPASSFILE, or the default pgpass location)
          {MigrationRequest.StatementTimeoutVariable}   optional, seconds, default 3600

        Ctrl-C, SIGTERM or SIGHUP stops cleanly (exit 1); a second one ends the process at once with the system's signal status,
        and the server may keep running the current statement until it finishes or the statement timeout stops it.

        Progress is logged to standard output; warnings, usage, errors and the failure text go to standard error.

        exit codes:
          0  done, or nothing to apply
          1  failed: read the message; after an interrupt, run migrate again
          2  bad usage or configuration
          3  refused: the role, or a migration history that does not fit this build
             (ahead of it, or a pending migration that sorts before an applied one)
          4  another migrate is running
        """;

    public static async Task<int> RunAsync(
        string[] args,
        IReadOnlyDictionary<string, string?> environment,
        TextWriter error,
        Func<MigrationRequest, CancellationToken, Task<MigrationResult>> migrate,
        CancellationToken cancellationToken)
    {
        var commands = new Dictionary<string, Func<Task<int>>>(StringComparer.Ordinal)
        {
            ["migrate"] = () => MigrateAsync(environment, error, migrate, cancellationToken),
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
}
