using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Magntre.Ledger.Persistence;

public static class SchemaLock
{
    internal const string ApplicationName = "magntre-check";
    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(15);

    public static async Task<SchemaLockResult> CheckAsync(
        SchemaLockRequest request,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var step = "connecting";
        try
        {
            await using var connection = new NpgsqlConnection(SessionConnectionString(request));
            await connection.OpenAsync(cancellationToken);

            step = "reading the role";
            SchemaLockLog.Step(logger, step);
            var facts = await RoleFactsReader.ReadAsync(connection, RoleJudgement.ServerRole, cancellationToken);
            SchemaLockLog.Checking(logger, connection.Database, facts.CurrentUser);
            var refusals = RoleJudgement.ServerRefusals(facts).Select(text => Refusal("role", text)).ToList();

            step = "reading the migration history";
            SchemaLockLog.Step(logger, step);
            await using var context = new LedgerDbContext(LedgerDbContext.CreateOptions(connection, CommandTimeout), tenant: null);
            var compiled = context.Database.GetMigrations().ToList();
            var applied = (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ToList();
            if (SchemaLockJudgement.History(applied, compiled) is { } history)
            {
                refusals.Add(Refusal("history", history));
            }

            step = "reading the catalog";
            SchemaLockLog.Step(logger, step);
            var tables = await SchemaCatalog.ReadTablesAsync(connection, cancellationToken);
            var functions = await SchemaCatalog.ReadTenantFunctionsAsync(connection, cancellationToken);
            var triggers = await SchemaCatalog.ReadTriggersAsync(connection, cancellationToken);
            refusals.AddRange(SchemaLockJudgement.Catalog(tables, functions).Select(text => Refusal("catalog", text)));
            refusals.AddRange(SchemaLockJudgement.Triggers(tables, triggers, applied).Select(text => Refusal("catalog", text)));

            if (refusals.Count > 0)
            {
                return new SchemaLockResult(SchemaLockOutcome.Refused, string.Join(Environment.NewLine, refusals));
            }

            SchemaLockLog.Passed(logger);
            return new SchemaLockResult(SchemaLockOutcome.Passed, "The database fits this build.");
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            return new SchemaLockResult(SchemaLockOutcome.Failed, $"Cancelled while {step}. The database was not changed.");
        }
        catch (Exception exception)
        {
            return new SchemaLockResult(
                SchemaLockOutcome.Failed,
                $"Could not complete the check while {step}: {FailureText.Reason(exception)}. The database was not changed, and the server must not start until the check passes.");
        }
    }

    internal static string SessionConnectionString(SchemaLockRequest request) =>
        new NpgsqlConnectionStringBuilder(request.ConnectionString)
        {
            Pooling = false,
            ApplicationName = ApplicationName,
            Timeout = (int)ConnectTimeout.TotalSeconds,
            CommandTimeout = (int)CommandTimeout.TotalSeconds,
        }.ConnectionString;

    private static string Refusal(string kind, string text) => $"refused ({kind}): {text}";
}
