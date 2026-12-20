using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Magntre.Core.Persistence;

public static class SchemaMigrator
{
    internal const string ApplicationName = "magntre-migrate";
    internal const long LockKey = 0x4D41474E5452454D;
    internal static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan ClientGrace = TimeSpan.FromSeconds(30);

    public static Task<MigrationResult> MigrateAsync(
        MigrationRequest request,
        ILogger logger,
        CancellationToken cancellationToken) =>
        RunAsync(
            request,
            logger,
            connection => CreateContext(connection, request),
            cancellationToken);

    internal static async Task<MigrationResult> RunAsync(
        MigrationRequest request,
        ILogger logger,
        Func<DbConnection, DbContext> createContext,
        CancellationToken cancellationToken,
        string serverRole = RoleJudgement.ServerRole)
    {
        var step = "connecting";
        string? inProgress = null;
        var pending = new List<string>();
        try
        {
            await using var connection = new NpgsqlConnection(SessionConnectionString(request));
            await connection.OpenAsync(cancellationToken);
            var clientCheck = await SetLimitsAsync(connection, request.StatementTimeout, cancellationToken);

            step = "reading the role";
            var facts = await ReadRoleFactsAsync(connection, serverRole, cancellationToken);
            var refusals = RoleJudgement.Refusals(facts, serverRole);
            if (refusals.Count > 0)
            {
                return new MigrationResult(
                    MigrationOutcome.Refused,
                    $"Refusing to migrate: {string.Join("; ", refusals)}. Use a dedicated migration role: not a superuser, no BYPASSRLS, no CREATEROLE, no REPLICATION, and no membership in the server role or the host-access roles. Nothing was changed.");
            }

            step = "taking the lock";
            if (!await TryLockAsync(connection, cancellationToken))
            {
                return new MigrationResult(MigrationOutcome.Busy, "Another migrate is running against this database, and this run changed nothing. Wait for it to finish and run this again; the lock is released when its session ends. Its session shows as application_name magntre-migrate in pg_stat_activity; if no run is active, a killed run's backend may still hold the lock until its statement ends, and pg_terminate_backend ends it.");
            }

            step = "reading the migration history";
            await using var context = createContext(connection);
            var compiled = context.Database.GetMigrations().ToList();
            var applied = (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ToList();
            pending.AddRange(await context.Database.GetPendingMigrationsAsync(cancellationToken));
            var refusal = MigrationHistory.Refusal(applied, compiled, pending);
            if (refusal is not null)
            {
                return new MigrationResult(MigrationOutcome.Refused, refusal);
            }

            if (!clientCheck)
            {
                MigratorLog.ClientCheckUnsupported(logger);
            }

            MigratorLog.Starting(
                logger,
                connection.Database,
                facts.CurrentUser,
                (int)LockTimeout.TotalSeconds,
                (int)request.StatementTimeout.TotalSeconds);
            var migrator = context.GetService<IMigrator>();
            var count = 0;
            foreach (var id in pending.ToList())
            {
                step = $"applying migration {id}";
                inProgress = id;
                MigratorLog.Applying(logger, id);
                var clock = Stopwatch.StartNew();
                await migrator.MigrateAsync(id, cancellationToken);
                MigratorLog.Applied(logger, id, clock.ElapsedMilliseconds);
                pending.Remove(id);
                inProgress = null;
                count++;
            }

            MigratorLog.Finished(logger, count);
            return new MigrationResult(
                MigrationOutcome.Done,
                count == 0 ? "Nothing to apply." : $"Applied {count} migration(s).",
                count);
        }
        catch (Exception exception) when (IsInterrupt(exception, cancellationToken))
        {
            return new MigrationResult(MigrationOutcome.Failed, Cancelled(step, inProgress, pending));
        }
        catch (Exception exception)
        {
            return new MigrationResult(MigrationOutcome.Failed, Describe(exception, step, inProgress, pending, request));
        }
    }

    private static bool IsInterrupt(Exception exception, CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested
        && exception is not PostgresException { SqlState: not PostgresErrorCodes.QueryCanceled };

    internal static string Cancelled(string step, string? inProgress, IReadOnlyCollection<string> pending) =>
        $"Cancelled while {step}. {Effect(inProgress)} Run migrate again to continue.{Remaining(pending)}";

    private static string Effect(string? inProgress) =>
        inProgress is null
            ? "Nothing was changed."
            : "A migration that did not commit is rolled back as a whole, and migrations already applied stay applied; if the connection dropped while committing, that migration may have been applied, and the next run shows what remains.";

    private static string Remaining(IReadOnlyCollection<string> pending) =>
        pending.Count == 0 ? "" : $" Still pending: {string.Join(", ", pending)}.";

    internal static string Describe(Exception exception, string step, string? inProgress, IReadOnlyCollection<string> pending, MigrationRequest request)
    {
        var postgres = exception as PostgresException ?? exception.InnerException as PostgresException;
        var reason = postgres is null
            ? Chain(exception)
            : $"{postgres.SqlState} {postgres.MessageText}";
        return $"Failed while {step}: {reason}.{Remaining(pending)} {Effect(inProgress)} {Advice(postgres?.SqlState)} Lock timeout {(int)LockTimeout.TotalSeconds} s, statement timeout {(int)request.StatementTimeout.TotalSeconds} s.";
    }

    private static string Advice(string? sqlState) =>
        sqlState switch
        {
            "57014" => $"The statement was cancelled: if the statement timeout stopped it, raise {MigrationRequest.StatementTimeoutVariable} when the migration needs longer, then run migrate again.",
            "28P01" => "The password was rejected: check the password file (PGPASSFILE, or the default pgpass location), then run migrate again.",
            "3D000" => "The database does not exist: the operator creates it first (ADR 0007), then run migrate again.",
            "55P03" => "Another session holds a lock this migration needs and the lock timeout is fixed: stop that session or wait, then run migrate again.",
            _ => "Fix the cause and run migrate again.",
        };

    internal static string SessionConnectionString(MigrationRequest request) =>
        new NpgsqlConnectionStringBuilder(request.ConnectionString)
        {
            Pooling = false,
            ApplicationName = ApplicationName,
            TcpKeepAlive = true,
            TcpKeepAliveTime = 30,
            TcpKeepAliveInterval = 10,
        }.ConnectionString;

    internal static CoreDbContext CreateContext(DbConnection connection, MigrationRequest request) =>
        new(CoreDbContext.CreateOptions(connection, ClientCommandTimeout(request)), tenant: null);

    internal static TimeSpan ClientCommandTimeout(MigrationRequest request) => request.StatementTimeout + ClientGrace;

    private static string Chain(Exception exception)
    {
        var messages = new List<string>();
        for (var next = exception; next is not null; next = next.InnerException)
        {
            var message = next.Message.TrimEnd('.');
            if (!messages.Contains(message))
            {
                messages.Add(message);
            }
        }

        return string.Join(": ", messages);
    }

    private static async Task<bool> SetLimitsAsync(NpgsqlConnection connection, TimeSpan statementTimeout, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT set_config('lock_timeout', @lock, false), set_config('statement_timeout', @statement, false),
                set_config('tcp_keepalives_idle', '30', false), set_config('tcp_keepalives_interval', '10', false),
                set_config('tcp_keepalives_count', '3', false)
            """,
            connection);
        command.Parameters.AddWithValue("lock", ((long)LockTimeout.TotalMilliseconds).ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("statement", ((long)statementTimeout.TotalMilliseconds).ToString(CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync(cancellationToken);
        return await TryDetectVanishedClientAsync(connection, cancellationToken);
    }

    private static async Task<bool> TryDetectVanishedClientAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT set_config('client_connection_check_interval', '10000', false)", connection);
        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
            return true;
        }
        catch (PostgresException exception) when (exception.SqlState is PostgresErrorCodes.InvalidParameterValue or PostgresErrorCodes.UndefinedObject)
        {
            return false;
        }
    }

    private static async Task<bool> TryLockAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", connection);
        command.Parameters.AddWithValue("key", LockKey);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static async Task<RoleFacts> ReadRoleFactsAsync(NpgsqlConnection connection, string serverRole, CancellationToken cancellationToken)
    {
        string sessionUser;
        string currentUser;
        bool serverIsMember;
        await using (var command = new NpgsqlCommand(
            """
            SELECT session_user::text, current_user::text,
                EXISTS (
                    SELECT 1 FROM pg_roles server, pg_roles me
                    WHERE server.rolname = @server AND me.rolname = current_user
                        AND pg_has_role(server.oid, me.oid, 'MEMBER'))
            """,
            connection))
        {
            command.Parameters.AddWithValue("server", serverRole);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            sessionUser = reader.GetString(0);
            currentUser = reader.GetString(1);
            serverIsMember = reader.GetBoolean(2);
        }

        var memberships = new List<RoleRow>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT rolname::text, rolsuper, rolbypassrls, rolcreaterole, rolreplication
            FROM pg_roles
            WHERE pg_has_role(current_user, oid, 'MEMBER')
            ORDER BY rolname
            """,
            connection))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                memberships.Add(new RoleRow(reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2), reader.GetBoolean(3), reader.GetBoolean(4)));
            }
        }

        return new RoleFacts(sessionUser, currentUser, serverIsMember, memberships);
    }
}
