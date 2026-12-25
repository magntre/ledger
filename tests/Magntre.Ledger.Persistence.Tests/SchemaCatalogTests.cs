using Microsoft.EntityFrameworkCore;

namespace Magntre.Ledger.Persistence.Tests;

public class SchemaCatalogTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    private const string Server = TestCluster.ServerRole;
    private const string Migrator = TestCluster.MigratorRole;

    [Fact]
    public async Task EveryTable_HasForcedRowLevelSecurityAndOneTenantPolicy()
    {
        await using var connection = await database.OpenAsync();

        var tables = await SchemaCatalog.ReadTablesAsync(connection, TestContext.Current.CancellationToken);

        Assert.Equal(["accounts", "entries", "ledger_locks", "ledgers", "lines"], tables.Select(table => table.Name).Order());
        Assert.All(tables, table => Assert.Equal(new TableFacts(table.Name, true, true, true, 1, 1), table));
    }

    [Fact]
    public async Task NoFunction_IsSecurityDefiner() =>
        Assert.Empty(await database.ColumnAsync(
            "SELECT proname FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast') AND prosecdef"));

    [Fact]
    public async Task EveryTriggerFunction_PinsItsSearchPath()
    {
        var functions = await database.ColumnAsync("""
            SELECT p.proname FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast') AND p.prorettype = 'trigger'::regtype
            ORDER BY 1
            """);
        var pinned = await database.ColumnAsync("""
            SELECT p.proname FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast') AND p.prorettype = 'trigger'::regtype
              AND p.proconfig @> ARRAY['search_path=pg_catalog, public, pg_temp']
            ORDER BY 1
            """);

        Assert.Equal(["check_account_balance_rules", "check_entry_balanced", "check_lock_moves_forward", "check_period_is_open", "check_reversal", "reject_journal_change", "stamp_entry_transaction", "stamp_line_from_entry"], functions);
        Assert.Equal(functions, pinned);
    }

    [Fact]
    public async Task TheMigratedSchema_HasExactlyTheJournalAndLockTriggers() =>
        Assert.Equal(
            [
                "entries.entries_no_change",
                "entries.entries_no_truncate",
                "entries.entry_balanced",
                "entries.entry_keeps_balance_rules",
                "entries.entry_period_is_open",
                "entries.entry_reversal_is_mirror",
                "entries.entry_transaction_id",
                "ledger_locks.ledger_lock_moves_forward",
                "ledger_locks.ledger_locks_no_change",
                "ledger_locks.ledger_locks_no_truncate",
                "lines.line_in_entry_transaction",
                "lines.lines_no_change",
                "lines.lines_no_truncate",
            ],
            await database.ColumnAsync("""
                SELECT c.relname || '.' || t.tgname
                FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid
                WHERE NOT t.tgisinternal AND c.relnamespace = 'public'::regnamespace
                ORDER BY 1
                """));

    [Fact]
    public async Task TheMigratedSchema_HasTheUniqueIndexesThatIdempotencyRelyOn() =>
        Assert.Equal(
            [
                "ux_accounts_external_id:tenant_id,ledger_id,external_id",
                "ux_entries_external_id:tenant_id,ledger_id,external_id",
                "ux_entries_reverses_entry_id:tenant_id,ledger_id,reverses_entry_id",
                "ux_ledgers_external_id:tenant_id,external_id",
            ],
            await database.ColumnAsync("""
                SELECT i.relname || ':' || string_agg(a.attname, ',' ORDER BY k.position)
                FROM pg_index x
                JOIN pg_class i ON i.oid = x.indexrelid
                CROSS JOIN LATERAL unnest(x.indkey) WITH ORDINALITY AS k(attnum, position)
                JOIN pg_attribute a ON a.attrelid = x.indrelid AND a.attnum = k.attnum
                WHERE x.indisunique AND i.relname LIKE 'ux\_%'
                GROUP BY i.relname
                ORDER BY 1
                """));

    [Fact]
    public async Task TheMigratedSchema_IndexesLinesByKeyAndByAccountAndDateCarryingTheAmounts() =>
        Assert.Equal(
            [
                "PK_lines:tenant_id,ledger_id,entry_id,position+",
                "ix_lines_account_posting_date:tenant_id,ledger_id,account_id,posting_date,entry_id,position+amount,currency,side",
            ],
            await database.ColumnAsync("""
                SELECT i.relname || ':'
                       || string_agg(a.attname, ',' ORDER BY k.position) FILTER (WHERE k.position <= x.indnkeyatts) || '+'
                       || COALESCE(string_agg(a.attname, ',' ORDER BY k.position) FILTER (WHERE k.position > x.indnkeyatts), '')
                FROM pg_index x
                JOIN pg_class i ON i.oid = x.indexrelid
                CROSS JOIN LATERAL unnest(x.indkey) WITH ORDINALITY AS k(attnum, position)
                JOIN pg_attribute a ON a.attrelid = x.indrelid AND a.attnum = k.attnum
                WHERE x.indrelid = 'lines'::regclass
                GROUP BY i.relname, x.indnkeyatts
                ORDER BY i.relname COLLATE "C"
                """));

    [Fact]
    public async Task ServerRole_HasExactlyTheAllowedTablePrivileges()
    {
        var granted = await database.ColumnAsync("""
            SELECT c.relname || ':' || p.privilege
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            CROSS JOIN (VALUES ('SELECT'), ('INSERT'), ('UPDATE'), ('DELETE'), ('TRUNCATE'), ('REFERENCES'), ('TRIGGER'), ('MAINTAIN')) AS p(privilege)
            WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast') AND c.relkind IN ('r', 'p', 'v', 'm', 'f', 'S')
              AND has_table_privilege('magntre_server', c.oid, p.privilege)
            UNION ALL
            SELECT c.relname || ':USAGE'
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast') AND c.relkind = 'S'
              AND CASE WHEN c.relkind = 'S' THEN has_sequence_privilege('magntre_server', c.oid, 'USAGE') ELSE false END
            ORDER BY 1
            """);

        Assert.Equal(
            ["__EFMigrationsHistory:SELECT", "accounts:INSERT", "accounts:SELECT", "entries:INSERT", "entries:SELECT", "ledger_locks:INSERT", "ledger_locks:SELECT", "ledgers:INSERT", "ledgers:SELECT", "lines:INSERT", "lines:SELECT"],
            granted);
    }

    [Fact]
    public async Task ServerRole_HasNoColumnLevelGrants() =>
        Assert.Empty(await database.ColumnAsync("""
            SELECT c.relname || '.' || a.attname || ':' || p.privilege
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
            CROSS JOIN (VALUES ('SELECT'), ('INSERT'), ('UPDATE'), ('REFERENCES')) AS p(privilege)
            WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
              AND c.relkind IN ('r', 'p', 'v', 'm', 'f')
              AND has_column_privilege('magntre_server', c.oid, a.attnum, p.privilege)
              AND NOT has_table_privilege('magntre_server', c.oid, p.privilege)
            """));

    [Fact]
    public async Task ServerRole_CanExecuteNoApplicationFunctionExceptTheTenantFunction()
    {
        var executable = await database.ColumnAsync("""
            SELECT p.proname FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast') AND has_function_privilege('magntre_server', p.oid, 'EXECUTE')
            """);

        Assert.Equal(["current_tenant_id"], executable);
    }

    [Fact]
    public async Task NoApplicationFunction_IsExecutableByPublic() =>
        Assert.Empty(await database.ColumnAsync("""
            SELECT p.proname FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
              AND (p.proacl IS NULL
                   OR EXISTS (SELECT 1 FROM aclexplode(p.proacl) a WHERE a.grantee = 0 AND a.privilege_type = 'EXECUTE'))
            """));

    [Fact]
    public async Task ServerRole_CannotChangeTheSchema()
    {
        var rights = await database.QueryAsync("""
            SELECT has_schema_privilege('magntre_server', 'public', 'CREATE'),
                   has_database_privilege('magntre_server', current_database(), 'CREATE'),
                   has_database_privilege('magntre_server', current_database(), 'TEMPORARY')
            """);

        Assert.Equal(new object[] { false, false, true }, rights.Single());
    }

    [Theory]
    [InlineData(Server)]
    [InlineData(Migrator)]
    public async Task Role_IsNotASuperuserAndCannotBypassRowLevelSecurity(string role)
    {
        var attributes = await database.QueryAsync(
            $"SELECT rolsuper, rolbypassrls, rolcreaterole, rolcreatedb FROM pg_roles WHERE rolname = '{role}'");

        Assert.Equal(new object[] { false, false, false, false }, attributes.Single());
    }

    [Fact]
    public async Task ServerRole_IsAMemberOfNoOtherRole()
    {
        Assert.Single(await database.ColumnAsync("SELECT rolname FROM pg_roles WHERE rolname = 'magntre_server'"));
        Assert.Empty(await database.ColumnAsync("""
            WITH RECURSIVE reached AS (
                SELECT oid FROM pg_roles WHERE rolname = 'magntre_server'
                UNION
                SELECT m.roleid FROM pg_auth_members m JOIN reached r ON m.member = r.oid)
            SELECT rolname FROM pg_roles WHERE oid IN (SELECT oid FROM reached) AND rolname <> 'magntre_server'
            """));
    }

    [Fact]
    public async Task ServerRole_OwnsNothing()
    {
        Assert.Single(await database.ColumnAsync("SELECT rolname FROM pg_roles WHERE rolname = 'magntre_server'"));
        var owned = await database.ColumnAsync("""
            WITH server AS (SELECT oid FROM pg_roles WHERE rolname = 'magntre_server')
            SELECT 'relation ' || relname FROM pg_class WHERE relowner IN (SELECT oid FROM server)
            UNION ALL SELECT 'function ' || proname FROM pg_proc WHERE proowner IN (SELECT oid FROM server)
            UNION ALL SELECT 'schema ' || nspname FROM pg_namespace WHERE nspowner IN (SELECT oid FROM server)
            UNION ALL SELECT 'database ' || datname FROM pg_database WHERE datdba IN (SELECT oid FROM server)
            """);

        Assert.Empty(owned);
    }

    [Fact]
    public async Task MigratorRole_OwnsEveryTable()
    {
        var owners = await database.QueryAsync("""
            SELECT c.relname, r.rolname FROM pg_class c
            JOIN pg_roles r ON r.oid = c.relowner
            WHERE c.relnamespace NOT IN (SELECT oid FROM pg_namespace WHERE nspname IN ('pg_catalog', 'information_schema', 'pg_toast'))
              AND c.relkind IN ('r', 'p')
            """);

        Assert.Contains(owners, owner => (string)owner[0]! == "ledgers");
        Assert.All(owners, owner => Assert.Equal(Migrator, (string)owner[1]!));
    }

    [Fact]
    public async Task ServerRole_CannotWriteTheMigrationHistory()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var context = database.Context(Server, tenant: null);

        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
            context.Database.ExecuteSqlRawAsync("DELETE FROM \"__EFMigrationsHistory\"", cancel));

        Assert.Equal("42501", error.SqlState);
        Assert.NotEmpty(await context.Database.GetAppliedMigrationsAsync(cancel));
    }
}
