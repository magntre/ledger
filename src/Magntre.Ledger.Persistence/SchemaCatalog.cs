using Npgsql;

namespace Magntre.Ledger.Persistence;

internal sealed record TableFacts(
    string Name,
    bool RowLevelSecurityEnabled,
    bool RowLevelSecurityForced,
    bool HasTenantColumn,
    long PolicyCount,
    long TenantPolicyCount);

internal sealed record FunctionFacts(bool SecurityDefiner);

internal sealed record TriggerFacts(
    string Table,
    string Name,
    string Function,
    char State,
    bool ForEachRow,
    bool Before,
    string Events,
    bool Deferrable,
    bool InitiallyDeferred,
    bool HasCondition,
    string SourceHash,
    bool SecurityDefiner,
    string Settings)
{
    private const int RowBit = 1;
    private const int BeforeBit = 2;

    private static readonly (int Bit, string Name)[] EventBits = [(4, "INSERT"), (8, "DELETE"), (16, "UPDATE"), (32, "TRUNCATE")];

    public static TriggerFacts FromCatalog(
        string table,
        string name,
        string function,
        char state,
        int type,
        bool deferrable,
        bool initiallyDeferred,
        bool hasCondition,
        string sourceHash,
        bool securityDefiner,
        string settings,
        bool hasColumnList) =>
        new(
            table,
            name,
            function,
            state,
            (type & RowBit) != 0,
            (type & BeforeBit) != 0,
            string.Join(',', EventBits.Where(entry => (type & entry.Bit) != 0).Select(entry => hasColumnList && entry.Name == "UPDATE" ? "UPDATE OF columns" : entry.Name)),
            deferrable,
            initiallyDeferred,
            hasCondition,
            sourceHash,
            securityDefiner,
            settings);
}

internal static class SchemaCatalog
{
    public const string TenantFunction = "current_tenant_id";

    public const string TenantPredicate = "(tenant_id = ( SELECT current_tenant_id() AS current_tenant_id))";

    public static async Task<IReadOnlyList<TableFacts>> ReadTablesAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT c.relname,
                   c.relrowsecurity,
                   c.relforcerowsecurity,
                   EXISTS (SELECT 1 FROM pg_attribute a
                           WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped),
                   (SELECT count(*) FROM pg_policy p WHERE p.polrelid = c.oid),
                   (SELECT count(*) FROM pg_policy p
                    WHERE p.polrelid = c.oid AND p.polpermissive AND p.polcmd = '*' AND p.polroles = '{0}'
                      AND pg_get_expr(p.polqual, p.polrelid) = @predicate
                      AND pg_get_expr(p.polwithcheck, p.polrelid) = @predicate)
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast') AND c.relkind IN ('r', 'p') AND c.relname <> '__EFMigrationsHistory'
            ORDER BY c.relname
            """,
            connection);
        command.Parameters.AddWithValue("predicate", TenantPredicate);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tables = new List<TableFacts>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tables.Add(new TableFacts(
                reader.GetString(0),
                reader.GetBoolean(1),
                reader.GetBoolean(2),
                reader.GetBoolean(3),
                reader.GetInt64(4),
                reader.GetInt64(5)));
        }

        return tables;
    }

    public static async Task<IReadOnlyList<TriggerFacts>> ReadTriggersAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT c.relname, t.tgname,
                   CASE WHEN pn.nspname = 'public' THEN p.proname ELSE pn.nspname || '.' || p.proname END,
                   t.tgenabled::text, t.tgtype::int, t.tgdeferrable, t.tginitdeferred,
                   t.tgqual IS NOT NULL, encode(sha256(convert_to(p.prosrc, 'UTF8')), 'hex'), p.prosecdef,
                   COALESCE(array_to_string(p.proconfig, ','), ''),
                   t.tgattr::text <> ''
            FROM pg_trigger t
            JOIN pg_class c ON c.oid = t.tgrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_proc p ON p.oid = t.tgfoid
            JOIN pg_namespace pn ON pn.oid = p.pronamespace
            WHERE NOT t.tgisinternal AND n.nspname = 'public'
            ORDER BY c.relname, t.tgname
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var triggers = new List<TriggerFacts>();
        while (await reader.ReadAsync(cancellationToken))
        {
            triggers.Add(TriggerFacts.FromCatalog(
                table: reader.GetString(0),
                name: reader.GetString(1),
                function: reader.GetString(2),
                state: reader.GetString(3)[0],
                type: reader.GetInt32(4),
                deferrable: reader.GetBoolean(5),
                initiallyDeferred: reader.GetBoolean(6),
                hasCondition: reader.GetBoolean(7),
                sourceHash: reader.GetString(8),
                securityDefiner: reader.GetBoolean(9),
                settings: reader.GetString(10),
                hasColumnList: reader.GetBoolean(11)));
        }

        return triggers;
    }

    public static async Task<IReadOnlyList<FunctionFacts>> ReadTenantFunctionsAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT p.prosecdef
            FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast') AND p.proname = @name
            """,
            connection);
        command.Parameters.AddWithValue("name", TenantFunction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var functions = new List<FunctionFacts>();
        while (await reader.ReadAsync(cancellationToken))
        {
            functions.Add(new FunctionFacts(reader.GetBoolean(0)));
        }

        return functions;
    }
}
