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

    [Theory]
    [InlineData("ALTER TABLE entries DISABLE TRIGGER entry_balanced", "trigger entry_balanced on table entries is not enabled")]
    [InlineData("ALTER TABLE lines DISABLE TRIGGER line_in_entry_transaction", "trigger line_in_entry_transaction on table lines is not enabled")]
    [InlineData("DROP TRIGGER entry_transaction_id ON entries", "trigger entry_transaction_id on table entries is missing")]
    [InlineData("DROP TRIGGER entry_balanced ON entries", "trigger entry_balanced on table entries is missing")]
    [InlineData("ALTER TABLE entries DISABLE TRIGGER entry_transaction_id", "trigger entry_transaction_id on table entries is not enabled")]
    [InlineData(
        "DROP TRIGGER entry_transaction_id ON entries; CREATE TRIGGER entry_transaction_id AFTER INSERT ON entries FOR EACH ROW EXECUTE FUNCTION stamp_entry_transaction()",
        "trigger entry_transaction_id on table entries is not the trigger this build installed: it must be BEFORE INSERT")]
    [InlineData("DROP TRIGGER line_in_entry_transaction ON lines", "trigger line_in_entry_transaction on table lines is missing")]
    [InlineData("ALTER TABLE entries ENABLE REPLICA TRIGGER entry_balanced", "trigger entry_balanced on table entries is not enabled (state 'R')")]
    [InlineData("ALTER FUNCTION check_entry_balanced() RESET search_path", "trigger entry_balanced on table entries does not run the check_entry_balanced() this build installed (differs in: search_path")]
    [InlineData("ALTER FUNCTION stamp_entry_transaction() RESET search_path", "trigger entry_transaction_id on table entries does not run the stamp_entry_transaction() this build installed (differs in: search_path")]
    [InlineData("ALTER FUNCTION stamp_entry_transaction() SECURITY DEFINER", "trigger entry_transaction_id on table entries does not run the stamp_entry_transaction() this build installed (differs in: security mode")]
    [InlineData("ALTER FUNCTION check_line_belongs_to_new_entry() SECURITY DEFINER", "trigger line_in_entry_transaction on table lines does not run the check_line_belongs_to_new_entry() this build installed (differs in: security mode")]
    [InlineData(
        "CREATE SCHEMA other; CREATE FUNCTION other.check_entry_balanced() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN NULL; END'; DROP TRIGGER entry_balanced ON entries; CREATE CONSTRAINT TRIGGER entry_balanced AFTER INSERT ON entries DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION other.check_entry_balanced()",
        "trigger entry_balanced on table entries does not run the check_entry_balanced() this build installed (differs in: function, it runs other.check_entry_balanced()")]
    [InlineData(
        "DROP TRIGGER entry_balanced ON entries; CREATE CONSTRAINT TRIGGER entry_balanced AFTER INSERT ON entries DEFERRABLE INITIALLY IMMEDIATE FOR EACH ROW EXECUTE FUNCTION check_entry_balanced()",
        "trigger entry_balanced on table entries is not the trigger this build installed: it must be AFTER INSERT, for each row, deferrable, deferred to commit, with no WHEN condition, and it is AFTER INSERT, for each row, deferrable, not deferred to commit")]
    [InlineData(
        "DROP TRIGGER line_in_entry_transaction ON lines; CREATE TRIGGER line_in_entry_transaction BEFORE INSERT ON lines FOR EACH ROW WHEN (false) EXECUTE FUNCTION check_line_belongs_to_new_entry()",
        "trigger line_in_entry_transaction on table lines is not the trigger this build installed: it must be BEFORE INSERT, for each row, not deferrable, not deferred to commit, with no WHEN condition, and it is BEFORE INSERT, for each row, not deferrable, not deferred to commit, with a WHEN condition")]
    [InlineData(
        "CREATE OR REPLACE FUNCTION check_entry_balanced() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN NULL; END'",
        "trigger entry_balanced on table entries does not run the check_entry_balanced() this build installed (differs in: body")]
    [InlineData("DROP TRIGGER entries_no_change ON entries", "trigger entries_no_change on table entries is missing")]
    [InlineData(
        "DROP TRIGGER lines_no_change ON lines; CREATE TRIGGER lines_no_change BEFORE DELETE OR UPDATE OF position ON lines FOR EACH ROW EXECUTE FUNCTION reject_journal_change()",
        "trigger lines_no_change on table lines is not the trigger this build installed: it must be BEFORE DELETE,UPDATE, for each row")]
    [InlineData("DROP TRIGGER lines_no_change ON lines", "trigger lines_no_change on table lines is missing")]
    [InlineData("DROP TRIGGER entries_no_truncate ON entries", "trigger entries_no_truncate on table entries is missing")]
    [InlineData("DROP TRIGGER lines_no_truncate ON lines", "trigger lines_no_truncate on table lines is missing")]
    [InlineData("ALTER TABLE entries DISABLE TRIGGER entry_period_is_open", "trigger entry_period_is_open on table entries is not enabled")]
    [InlineData("DROP TRIGGER ledger_lock_moves_forward ON ledger_locks", "trigger ledger_lock_moves_forward on table ledger_locks is missing")]
    [InlineData("DROP TRIGGER ledger_locks_no_change ON ledger_locks", "trigger ledger_locks_no_change on table ledger_locks is missing")]
    [InlineData("ALTER TABLE lines DISABLE TRIGGER lines_no_change", "trigger lines_no_change on table lines is not enabled")]
    [InlineData("ALTER TABLE entries DISABLE TRIGGER entries_no_truncate", "trigger entries_no_truncate on table entries is not enabled")]
    [InlineData(
        "DROP TRIGGER entries_no_change ON entries; CREATE TRIGGER entries_no_change BEFORE UPDATE ON entries FOR EACH ROW EXECUTE FUNCTION reject_journal_change()",
        "trigger entries_no_change on table entries is not the trigger this build installed: it must be BEFORE DELETE,UPDATE, for each row")]
    [InlineData(
        "DROP TRIGGER lines_no_truncate ON lines; CREATE TRIGGER lines_no_truncate AFTER TRUNCATE ON lines FOR EACH STATEMENT EXECUTE FUNCTION reject_journal_change()",
        "trigger lines_no_truncate on table lines is not the trigger this build installed: it must be BEFORE TRUNCATE, for each statement")]
    [InlineData(
        "CREATE OR REPLACE FUNCTION reject_journal_change() RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog, public, pg_temp AS 'BEGIN RETURN NULL; END'",
        "trigger entries_no_change on table entries does not run the reject_journal_change() this build installed (differs in: body")]
    [InlineData(
        "CREATE OR REPLACE FUNCTION check_period_is_open() RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog, public, pg_temp AS 'BEGIN RETURN NEW; END'",
        "trigger entry_period_is_open on table entries does not run the check_period_is_open() this build installed (differs in: body")]
    [InlineData(
        "CREATE OR REPLACE FUNCTION check_lock_moves_forward() RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog, public, pg_temp AS 'BEGIN RETURN NEW; END'",
        "trigger ledger_lock_moves_forward on table ledger_locks does not run the check_lock_moves_forward() this build installed (differs in: body")]
    public async Task A_journal_trigger_that_is_off_gone_or_replaced_is_refused(string sql, string expected)
    {
        var result = await BreakAndCheckAsync(sql);

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains($"refused (catalog): {expected}", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dropped_accounts_table_is_refused()
    {
        var result = await BreakAndCheckAsync("DROP TABLE accounts CASCADE");

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("refused (catalog): table accounts is missing although migration 20261221010506_CreateJournal is applied", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_dropped_journal_table_is_refused()
    {
        var result = await BreakAndCheckAsync("DROP TABLE lines");

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains("refused (catalog): table lines is missing although migration 20261221010506_CreateJournal is applied; migrate cannot recreate it, so restore the database from a backup", result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("entries")]
    [InlineData("lines")]
    [InlineData("accounts")]
    public async Task A_journal_table_without_its_tenant_policy_is_refused(string table)
    {
        var result = await BreakAndCheckAsync($"DROP POLICY tenant_isolation ON {table}");

        Assert.Equal(SchemaLockOutcome.Refused, result.Outcome);
        Assert.Contains($"table {table} must have exactly the one tenant policy", result.Message, StringComparison.Ordinal);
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
