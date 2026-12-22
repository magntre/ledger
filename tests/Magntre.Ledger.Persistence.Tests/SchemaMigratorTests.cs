using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public sealed class SchemaMigratorTests(TestCluster cluster) : IAsyncLifetime
{
    private sealed class Lines : ILogger
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    private readonly List<string> databases = [];
    private readonly List<string> roles = [];

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (var database in databases)
        {
            await cluster.DropDatabaseAsync(database);
        }

        foreach (var role in roles)
        {
            await cluster.ExecuteAsync($"DROP ROLE IF EXISTS \"{role}\"", CancellationToken.None);
        }
    }

    private static MigrationRequest Request(string connectionString) =>
        new(connectionString, MigrationRequest.DefaultStatementTimeout);

    private async Task<string> EmptyDatabaseAsync()
    {
        var name = await cluster.CreateEmptyDatabaseAsync(TestContext.Current.CancellationToken);
        databases.Add(name);
        return name;
    }

    private async Task<string> RoleAsync(string options, params string[] memberOf)
    {
        var name = $"migrate_test_{Guid.NewGuid():N}";
        var cancel = TestContext.Current.CancellationToken;
        await cluster.ExecuteAsync($"CREATE ROLE \"{name}\" {options}", cancel);
        roles.Add(name);
        foreach (var group in memberOf)
        {
            await cluster.ExecuteAsync($"GRANT \"{group}\" TO \"{name}\"", cancel);
        }

        return name;
    }

    private async Task<string?> RelationAsync(string database, string name)
    {
        await using var connection = new NpgsqlConnection(cluster.ConnectionString(database));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("SELECT to_regclass(@name)::text", connection);
        command.Parameters.AddWithValue("name", name);
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken) as string;
    }

    private async Task<List<string>> HistoryAsync(string database)
    {
        await using var connection = new NpgsqlConnection(cluster.ConnectionString(database));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("""SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" """, connection);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var ids = new List<string>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    private Task<MigrationResult> MigrateAsync(string database, string role) =>
        SchemaMigrator.MigrateAsync(
            Request(cluster.ConnectionString(database, role)),
            NullLogger.Instance,
            TestContext.Current.CancellationToken);

    [Fact]
    public async Task An_empty_database_is_migrated_and_a_second_run_applies_nothing()
    {
        var database = await EmptyDatabaseAsync();

        var lines = new Lines();
        var first = await SchemaMigrator.MigrateAsync(
            Request(cluster.ConnectionString(database, TestCluster.MigratorRole)),
            lines,
            TestContext.Current.CancellationToken);
        var second = await MigrateAsync(database, TestCluster.MigratorRole);

        using var model = new LedgerDbContext(LedgerDbContext.CreateOptions("Host=unused"), tenant: null);
        var migrations = model.Database.GetMigrations().Count();
        Assert.Equal(
            $"Migrating database {database} as role {TestCluster.MigratorRole}, lock timeout 5 s, statement timeout 3600 s",
            lines.Messages[0]);
        var progress = lines.Messages.Skip(1).SkipLast(1).ToList();
        Assert.Equal(2 * migrations, progress.Count);
        Assert.All(progress.Chunk(2), pair =>
        {
            Assert.StartsWith("Applying migration ", pair[0], StringComparison.Ordinal);
            Assert.StartsWith("Applied migration ", pair[1], StringComparison.Ordinal);
        });
        Assert.Equal($"Finished: {migrations} migration(s) applied", lines.Messages[^1]);
        Assert.Equal(MigrationOutcome.Done, first.Outcome);
        Assert.Equal(migrations, first.Applied);
        Assert.NotNull(await RelationAsync(database, "ledgers"));
        Assert.Equal(MigrationOutcome.Done, second.Outcome);
        Assert.Equal(0, second.Applied);
    }

    [Fact]
    public async Task A_held_lock_makes_the_run_stop_before_it_changes_anything()
    {
        var database = await EmptyDatabaseAsync();
        var cancel = TestContext.Current.CancellationToken;
        await using var holder = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(cluster.ConnectionString(database)) { Pooling = false }.ConnectionString);
        await holder.OpenAsync(cancel);
        await using (var hold = new NpgsqlCommand($"SELECT pg_advisory_lock({SchemaMigrator.LockKey})", holder))
        {
            await hold.ExecuteNonQueryAsync(cancel);
        }

        var result = await MigrateAsync(database, TestCluster.MigratorRole);

        Assert.Equal(MigrationOutcome.Busy, result.Outcome);
        Assert.Null(await RelationAsync(database, "ledgers"));
        Assert.Null(await RelationAsync(database, "\"__EFMigrationsHistory\""));
        Assert.False(await LockIsFreeAsync(database));

        await holder.CloseAsync();
        var retry = await MigrateAsync(database, TestCluster.MigratorRole);
        for (var attempt = 0; retry.Outcome == MigrationOutcome.Busy && attempt < 50; attempt++)
        {
            await Task.Delay(100, cancel);
            retry = await MigrateAsync(database, TestCluster.MigratorRole);
        }

        Assert.Equal(MigrationOutcome.Done, retry.Outcome);
        Assert.NotNull(await RelationAsync(database, "ledgers"));
    }

    private async Task<bool> LockIsFreeAsync(string database)
    {
        await using var other = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(cluster.ConnectionString(database)) { Pooling = false }.ConnectionString);
        await other.OpenAsync(TestContext.Current.CancellationToken);
        await using var attempt = new NpgsqlCommand($"SELECT pg_try_advisory_lock({SchemaMigrator.LockKey})", other);
        return (bool)(await attempt.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private async Task<bool> LockBecomesFreeAsync(string database)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (await LockIsFreeAsync(database))
            {
                return true;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        return false;
    }

    [Fact]
    public async Task The_lock_is_free_again_when_the_run_ends()
    {
        var database = await EmptyDatabaseAsync();
        var result = await MigrateAsync(database, TestCluster.MigratorRole);

        Assert.Equal(MigrationOutcome.Done, result.Outcome);
        Assert.True(await LockBecomesFreeAsync(database));
    }

    [Fact]
    public async Task A_database_with_a_migration_this_build_does_not_contain_is_refused()
    {
        var database = await EmptyDatabaseAsync();
        await MigrateAsync(database, TestCluster.MigratorRole);
        await using (var connection = new NpgsqlConnection(cluster.ConnectionString(database, TestCluster.MigratorRole)))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var insert = new NpgsqlCommand(
                """INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('99990101000000_FromTheFuture', '11.0.1')""",
                connection);
            await insert.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var result = await MigrateAsync(database, TestCluster.MigratorRole);

        Assert.Equal(MigrationOutcome.Refused, result.Outcome);
        Assert.Contains("99990101000000_FromTheFuture", result.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, string[]> RefusedRoles => new()
    {
        { "LOGIN SUPERUSER", [] },
        { "LOGIN BYPASSRLS", [] },
        { "LOGIN CREATEROLE", [] },
        { "LOGIN REPLICATION", [] },
        { "LOGIN", [TestCluster.ServerRole] },
        { "LOGIN", ["pg_write_server_files"] },
    };

    [Theory]
    [MemberData(nameof(RefusedRoles))]
    public async Task A_refused_role_changes_nothing(string options, string[] memberOf)
    {
        var database = await EmptyDatabaseAsync();
        var role = await RoleAsync(options, memberOf);

        var result = await MigrateAsync(database, role);

        Assert.Equal(MigrationOutcome.Refused, result.Outcome);
        Assert.Null(await RelationAsync(database, "\"__EFMigrationsHistory\""));
        Assert.Null(await RelationAsync(database, "ledgers"));
    }

    [Fact]
    public async Task A_role_that_reaches_a_bypass_role_through_two_levels_of_membership_is_refused()
    {
        var database = await EmptyDatabaseAsync();
        var inner = await RoleAsync("NOLOGIN BYPASSRLS");
        var outer = await RoleAsync("NOLOGIN", inner);
        var login = await RoleAsync("LOGIN", outer);

        var result = await MigrateAsync(database, login);

        Assert.Equal(MigrationOutcome.Refused, result.Outcome);
        Assert.Contains(inner, result.Message, StringComparison.Ordinal);
        Assert.Null(await RelationAsync(database, "\"__EFMigrationsHistory\""));
    }

    [Fact]
    public async Task A_server_role_that_is_a_member_of_the_migration_role_is_refused()
    {
        var database = await EmptyDatabaseAsync();
        var migrator = await RoleAsync("LOGIN");
        var server = await RoleAsync("LOGIN", migrator);
        var request = Request(cluster.ConnectionString(database, migrator));

        var result = await SchemaMigrator.RunAsync(
            request,
            NullLogger.Instance,
            connection => new LedgerDbContext(LedgerDbContext.CreateOptions(connection, TimeSpan.FromMinutes(1)), tenant: null),
            TestContext.Current.CancellationToken,
            server);

        Assert.Equal(MigrationOutcome.Refused, result.Outcome);
        Assert.Contains("server role is a member", result.Message, StringComparison.Ordinal);
        Assert.Null(await RelationAsync(database, "\"__EFMigrationsHistory\""));
    }

    [Fact]
    public async Task A_server_role_that_reaches_the_migration_role_through_a_group_is_refused()
    {
        var database = await EmptyDatabaseAsync();
        var migrator = await RoleAsync("LOGIN");
        var group = await RoleAsync("NOLOGIN", migrator);
        var server = await RoleAsync("LOGIN", group);

        var result = await SchemaMigrator.RunAsync(
            Request(cluster.ConnectionString(database, migrator)),
            NullLogger.Instance,
            connection => new LedgerDbContext(LedgerDbContext.CreateOptions(connection, TimeSpan.FromMinutes(1)), tenant: null),
            TestContext.Current.CancellationToken,
            server);

        Assert.Equal(MigrationOutcome.Refused, result.Outcome);
        Assert.Contains("server role is a member", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_that_switched_to_an_ordinary_role_is_refused()
    {
        var database = await EmptyDatabaseAsync();
        var ordinary = await RoleAsync("NOLOGIN");
        var login = await RoleAsync("LOGIN", ordinary);
        var connection = new NpgsqlConnectionStringBuilder(cluster.ConnectionString(database, login)) { Options = $"-c role={ordinary}" };

        var result = await SchemaMigrator.MigrateAsync(
            Request(connection.ConnectionString),
            NullLogger.Instance,
            TestContext.Current.CancellationToken);

        Assert.Equal(MigrationOutcome.Refused, result.Outcome);
        Assert.Null(await RelationAsync(database, "\"__EFMigrationsHistory\""));
    }

    [Fact]
    public async Task A_failing_migration_rolls_back_alone_and_the_earlier_ones_stay()
    {
        var database = await EmptyDatabaseAsync();

        var result = await SchemaMigrator.RunAsync(
            Request(cluster.ConnectionString(database, TestCluster.MigratorRole)),
            NullLogger.Instance,
            connection => new ScriptedContext(connection),
            TestContext.Current.CancellationToken);

        Assert.Equal(MigrationOutcome.Failed, result.Outcome);
        Assert.Contains(ScriptedContext.Failing, result.Message, StringComparison.Ordinal);
        Assert.Contains("22012", result.Message, StringComparison.Ordinal);
        Assert.Equal([ScriptedContext.Recording], await HistoryAsync(database));
        Assert.Null(await RelationAsync(database, "half_done"));
        Assert.True(await LockBecomesFreeAsync(database));
    }

    [Fact]
    public async Task A_pending_migration_that_sorts_before_an_applied_one_is_refused_and_changes_nothing()
    {
        var database = await EmptyDatabaseAsync();
        await using (var connection = new NpgsqlConnection(cluster.ConnectionString(database, TestCluster.MigratorRole)))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var setup = new NpgsqlCommand(
                $"""
                CREATE TABLE "__EFMigrationsHistory" ("MigrationId" varchar(150) PRIMARY KEY, "ProductVersion" varchar(32) NOT NULL);
                INSERT INTO "__EFMigrationsHistory" VALUES ('{ScriptedContext.Failing}', '11.0.1')
                """,
                connection);
            await setup.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var result = await SchemaMigrator.RunAsync(
            Request(cluster.ConnectionString(database, TestCluster.MigratorRole)),
            NullLogger.Instance,
            connection => new ScriptedContext(connection),
            TestContext.Current.CancellationToken);

        Assert.Equal(MigrationOutcome.Refused, result.Outcome);
        Assert.Contains(ScriptedContext.Recording, result.Message, StringComparison.Ordinal);
        Assert.Null(await RelationAsync(database, "recorded"));
        Assert.Equal([ScriptedContext.Failing], await HistoryAsync(database));
        Assert.True(await LockBecomesFreeAsync(database));
    }

    [Fact]
    public async Task The_limits_hold_for_the_migrations_themselves()
    {
        var database = await EmptyDatabaseAsync();
        var result = await SchemaMigrator.RunAsync(
            new MigrationRequest(cluster.ConnectionString(database, TestCluster.MigratorRole), TimeSpan.FromMinutes(90)),
            NullLogger.Instance,
            connection => new ScriptedContext(connection),
            TestContext.Current.CancellationToken);

        Assert.Equal(MigrationOutcome.Failed, result.Outcome);

        await using var connection = new NpgsqlConnection(cluster.ConnectionString(database));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("SELECT lock_timeout, statement_timeout, keepalives_idle, keepalives_interval, keepalives_count, connection_check FROM recorded", connection);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        Assert.Equal("5s", reader.GetString(0));
        Assert.Equal("90min", reader.GetString(1));
        Assert.Equal("30", reader.GetString(2));
        Assert.Equal("10", reader.GetString(3));
        Assert.Equal("3", reader.GetString(4));
        Assert.Equal("10s", reader.GetString(5));
    }

    private sealed class ScriptedContext(DbConnection connection) : DbContext(
        new DbContextOptionsBuilder<ScriptedContext>().UseNpgsql(connection).Options)
    {
        public const string Recording = "20260101000001_RecordLimits";
        public const string Failing = "20260101000002_FailAfterCreatingATable";
    }

    [DbContext(typeof(ScriptedContext))]
    [Migration(ScriptedContext.Recording)]
    private sealed class RecordLimits : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(
                "CREATE TABLE recorded AS SELECT current_setting('lock_timeout') AS lock_timeout, current_setting('statement_timeout') AS statement_timeout, current_setting('tcp_keepalives_idle') AS keepalives_idle, current_setting('tcp_keepalives_interval') AS keepalives_interval, current_setting('tcp_keepalives_count') AS keepalives_count, current_setting('client_connection_check_interval') AS connection_check");
    }

    [DbContext(typeof(ScriptedContext))]
    [Migration(ScriptedContext.Failing)]
    private sealed class FailAfterCreatingATable : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE TABLE half_done (id integer)");
            migrationBuilder.Sql("SELECT 1 / 0");
        }
    }
}
