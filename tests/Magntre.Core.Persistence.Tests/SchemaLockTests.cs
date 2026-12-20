using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Magntre.Core.Persistence.Tests;

public sealed class SchemaLockTests(TestCluster cluster) : IAsyncLifetime
{
    private const string Server = TestCluster.ServerRole;
    private const string Migrator = TestCluster.MigratorRole;

    private readonly List<ClonedDatabase> clones = [];
    private readonly List<string> emptyDatabases = [];
    private readonly List<string> roles = [];

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (var clone in clones)
        {
            await clone.DisposeAsync();
        }

        foreach (var name in emptyDatabases)
        {
            await cluster.DropDatabaseAsync(name);
        }

        foreach (var role in roles)
        {
            await cluster.ExecuteAsync($"DROP ROLE IF EXISTS \"{role}\"", CancellationToken.None);
        }
    }

    private async Task<ClonedDatabase> CloneAsync()
    {
        var clone = new ClonedDatabase(cluster);
        await clone.InitializeAsync();
        clones.Add(clone);
        return clone;
    }

    private static Task<SchemaLockResult> CheckAsync(string connectionString) =>
        CheckWithTokenAsync(connectionString, TestContext.Current.CancellationToken);

    private static Task<SchemaLockResult> CheckWithTokenAsync(string connectionString, CancellationToken cancellationToken) =>
        SchemaLock.CheckAsync(
            new SchemaLockRequest(new NpgsqlConnectionStringBuilder(connectionString) { SslMode = SslMode.Disable }.ConnectionString),
            NullLogger.Instance,
            cancellationToken);

    private async Task<SchemaLockResult> BreakAndCheckAsync(string sql)
    {
        var database = await CloneAsync();
        await database.ExecuteAsync(sql, Migrator, tenant: null);
        return await CheckAsync(database.ConnectionString(Server));
    }

    [Fact]
    public async Task A_migrated_database_passes_as_the_server_role()
    {
        var database = await CloneAsync();

        var result = await CheckAsync(database.ConnectionString(Server));

        Assert.Equal(SchemaLockOutcome.Passed, result.Outcome);
    }

    [Fact]
    public async Task Row_level_security_switched_off_is_refused()
    {
        var result = await BreakAndCheckAsync("ALTER TABLE ledgers DISABLE ROW LEVEL SECURITY");

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("refused (catalog): row-level security is off on table ledgers", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Row_level_security_that_is_not_forced_is_refused()
    {
        var result = await BreakAndCheckAsync("ALTER TABLE ledgers NO FORCE ROW LEVEL SECURITY");

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("not forced on table ledgers", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dropped_policy_is_refused()
    {
        var result = await BreakAndCheckAsync("DROP POLICY tenant_isolation ON ledgers");

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("table ledgers must have exactly the one tenant policy", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_policy_replaced_by_one_that_lets_every_row_through_is_refused()
    {
        var result = await BreakAndCheckAsync("""
            DROP POLICY tenant_isolation ON ledgers;
            CREATE POLICY tenant_isolation ON ledgers USING (true) WITH CHECK (true)
            """);

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("has 1 policy of which 0 match it", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_permissive_policy_is_refused()
    {
        var result = await BreakAndCheckAsync("CREATE POLICY open ON ledgers USING (true)");

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("has 2 policies of which 1 match it", result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("AS RESTRICTIVE")]
    [InlineData("TO magntre_server")]
    [InlineData("FOR UPDATE")]
    public async Task A_tenant_policy_with_the_wrong_scope_is_refused(string scope)
    {
        var result = await BreakAndCheckAsync($"""
            DROP POLICY tenant_isolation ON ledgers;
            CREATE POLICY tenant_isolation ON ledgers {scope}
                USING (tenant_id = (SELECT current_tenant_id()))
                WITH CHECK (tenant_id = (SELECT current_tenant_id()))
            """);

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("refused (catalog): table ledgers must have exactly the one tenant policy", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_table_without_a_tenant_column_is_refused()
    {
        var result = await BreakAndCheckAsync("ALTER TABLE ledgers DROP COLUMN tenant_id CASCADE");

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("table ledgers has no tenant_id column", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tenant_function_that_is_security_definer_is_refused()
    {
        var result = await BreakAndCheckAsync("ALTER FUNCTION current_tenant_id() SECURITY DEFINER");

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("is SECURITY DEFINER", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_tenant_function_is_refused()
    {
        var result = await BreakAndCheckAsync("DROP FUNCTION current_tenant_id() CASCADE");

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("function current_tenant_id() is missing", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_history_the_server_cannot_read_fails_closed_and_says_where()
    {
        var result = await BreakAndCheckAsync("REVOKE SELECT ON \"__EFMigrationsHistory\" FROM magntre_server");

        Assert.Equal(SchemaLockOutcome.Failed, result.Outcome);
        Assert.Contains("while reading the migration history: 42501", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_policy_whose_check_expression_lets_every_row_in_is_refused()
    {
        var result = await BreakAndCheckAsync("""
            DROP POLICY tenant_isolation ON ledgers;
            CREATE POLICY tenant_isolation ON ledgers
                USING (tenant_id = (SELECT current_tenant_id()))
                WITH CHECK (true)
            """);

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("refused (catalog): table ledgers must have exactly the one tenant policy", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_policy_whose_read_expression_lets_every_row_through_is_refused()
    {
        var result = await BreakAndCheckAsync("""
            DROP POLICY tenant_isolation ON ledgers;
            CREATE POLICY tenant_isolation ON ledgers
                USING (true)
                WITH CHECK (tenant_id = (SELECT current_tenant_id()))
            """);

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("refused (catalog): table ledgers must have exactly the one tenant policy", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_role_that_inherits_ownership_of_the_tables_is_refused()
    {
        var database = await CloneAsync();
        var cancel = TestContext.Current.CancellationToken;
        var group = $"lock_test_group_{Guid.NewGuid():N}";
        var login = $"lock_test_login_{Guid.NewGuid():N}";
        await cluster.ExecuteAsync($"CREATE ROLE \"{group}\" NOLOGIN", cancel);
        roles.Add(group);
        await cluster.ExecuteAsync($"CREATE ROLE \"{login}\" LOGIN IN ROLE \"{group}\"", cancel);
        roles.Insert(0, login);
        await database.QueryAsync($"ALTER TABLE ledgers OWNER TO \"{group}\"");
        await database.QueryAsync($"GRANT SELECT ON \"__EFMigrationsHistory\" TO \"{login}\"");

        var result = await CheckAsync(database.ConnectionString(login));

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("inherits ownership of", result.Message, StringComparison.Ordinal);
        Assert.Contains("relation ledgers", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_session_that_switched_role_at_start_is_refused()
    {
        var database = await CloneAsync();
        var connection = new NpgsqlConnectionStringBuilder(database.ConnectionString()) { Options = $"-c role={Server}" }.ConnectionString;

        var result = await CheckAsync(connection);

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("without SET ROLE", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_database_behind_the_build_is_refused_and_says_to_run_migrate()
    {
        var result = await BreakAndCheckAsync("DELETE FROM \"__EFMigrationsHistory\"");

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("refused (history): the database is behind this build", result.Message, StringComparison.Ordinal);
        Assert.Contains("run migrate", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_database_ahead_of_the_build_is_refused()
    {
        var result = await BreakAndCheckAsync(
            "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ('29990101000000_Later', '11.0.0')");

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("ahead of this build", result.Message, StringComparison.Ordinal);
        Assert.Contains("29990101000000_Later", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_database_without_a_history_table_counts_as_behind()
    {
        var name = await cluster.CreateEmptyDatabaseAsync(TestContext.Current.CancellationToken);
        emptyDatabases.Add(name);

        var result = await CheckAsync(cluster.ConnectionString(name, Server));

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("behind", result.Message, StringComparison.Ordinal);
        Assert.Contains("applied no migrations", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_role_that_owns_the_tables_is_refused_as_the_server()
    {
        var database = await CloneAsync();

        var result = await CheckAsync(database.ConnectionString(Migrator));

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("refused (role): role magntre_migrator owns", result.Message, StringComparison.Ordinal);
        Assert.Contains("relation ledgers", result.Message, StringComparison.Ordinal);
        Assert.Contains("function current_tenant_id", result.Message, StringComparison.Ordinal);
        Assert.Contains("database magntre_test_", result.Message, StringComparison.Ordinal);
        Assert.Contains("is the migration role", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_that_cannot_reach_the_database_fails_closed_and_says_where()
    {
        var result = await CheckAsync("Host=127.0.0.1;Port=1;Username=x;Database=x;Timeout=3");

        Assert.Equal(SchemaLockOutcome.Failed, result.Outcome);
        Assert.Contains("while connecting", result.Message, StringComparison.Ordinal);
        Assert.Contains("must not start", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cancelled_check_fails_and_says_it_was_cancelled()
    {
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        var result = await CheckWithTokenAsync("Host=127.0.0.1;Port=1;Username=x;Database=x;Timeout=3", source.Token);

        Assert.Equal(SchemaLockOutcome.Failed, result.Outcome);
        Assert.StartsWith("Cancelled while connecting", result.Message, StringComparison.Ordinal);
    }
}
