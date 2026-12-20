using Npgsql;

namespace Magntre.Core.Persistence;

internal sealed record TableFacts(
    string Name,
    bool RowLevelSecurityEnabled,
    bool RowLevelSecurityForced,
    bool HasTenantColumn,
    long PolicyCount,
    long TenantPolicyCount);

internal sealed record FunctionFacts(bool SecurityDefiner);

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
