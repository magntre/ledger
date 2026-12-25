using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

internal sealed record SchemaFact(string Kind, string Table, string Name, string Definition, bool CanRefuseAWrite)
{
    public const string TableKind = "table";
    public const string ColumnKind = "column";

    private const string Query = """
        WITH relations AS (
            SELECT c.* FROM pg_class c WHERE c.relnamespace = 'public'::regnamespace AND c.relkind IN ('r', 'p', 'v', 'm', 'f', 'S')),
        functions AS (
            SELECT p.* FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace)
        SELECT 'table', c.relname, c.relname,
               concat_ws(' ', c.relkind, c.relrowsecurity, c.relforcerowsecurity), false
        FROM relations c
        UNION ALL
        SELECT 'column', c.relname, a.attname,
               concat_ws(' ', format_type(a.atttypid, a.atttypmod), a.attnotnull, a.attidentity, a.attgenerated,
                         (SELECT l.collname FROM pg_collation l WHERE l.oid = a.attcollation),
                         pg_get_expr(d.adbin, d.adrelid)),
               a.attnotnull AND d.oid IS NULL AND a.attidentity = ''
        FROM relations c
        JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
        LEFT JOIN pg_attrdef d ON d.adrelid = c.oid AND d.adnum = a.attnum
        UNION ALL
        SELECT 'constraint', c.relname, k.conname, concat_ws(' ', pg_get_constraintdef(k.oid), k.convalidated), true
        FROM relations c JOIN pg_constraint k ON k.conrelid = c.oid AND k.contype NOT IN ('n', 't')
        UNION ALL
        SELECT 'index', c.relname, i.relname, pg_get_indexdef(x.indexrelid), x.indisunique
        FROM relations c JOIN pg_index x ON x.indrelid = c.oid JOIN pg_class i ON i.oid = x.indexrelid
        UNION ALL
        SELECT 'trigger', c.relname, t.tgname, concat_ws(' ', pg_get_triggerdef(t.oid), t.tgenabled), true
        FROM relations c JOIN pg_trigger t ON t.tgrelid = c.oid AND NOT t.tgisinternal
        UNION ALL
        SELECT 'policy', c.relname, p.polname,
               concat_ws(' ', p.polcmd, p.polpermissive, p.polroles::regrole[]::text,
                         pg_get_expr(p.polqual, p.polrelid), pg_get_expr(p.polwithcheck, p.polrelid)),
               true
        FROM relations c JOIN pg_policy p ON p.polrelid = c.oid
        UNION ALL
        SELECT 'function', '', f.oid::regprocedure::text, pg_get_functiondef(f.oid), false
        FROM functions f
        UNION ALL
        SELECT 'grant', c.relname, concat_ws(' ', g.grantee::regrole, g.privilege_type, 'by', g.grantor::regrole), g.is_grantable::text, false
        FROM relations c CROSS JOIN LATERAL aclexplode(c.relacl) g
        UNION ALL
        SELECT 'grant', '', concat_ws(' ', f.oid::regprocedure, g.grantee::regrole, g.privilege_type, 'by', g.grantor::regrole), g.is_grantable::text, false
        FROM functions f CROSS JOIN LATERAL aclexplode(f.proacl) g
        """;

    public static async Task<IReadOnlyList<SchemaFact>> ReadAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(Query, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var facts = new List<SchemaFact>();
        while (await reader.ReadAsync(cancellationToken))
        {
            facts.Add(new SchemaFact(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetBoolean(4)));
        }

        return facts;
    }

    public static IReadOnlyList<string> Broken(IReadOnlyList<SchemaFact> released, IReadOnlyList<SchemaFact> latest)
    {
        var held = latest.ToDictionary(fact => (fact.Kind, fact.Table, fact.Name));
        var known = released.Select(fact => (fact.Kind, fact.Table, fact.Name)).ToHashSet();
        var tables = released.Where(fact => fact.Kind == TableKind).Select(fact => fact.Table).ToHashSet(StringComparer.Ordinal);
        return released
            .Where(fact => held.GetValueOrDefault((fact.Kind, fact.Table, fact.Name)) is not { } now || now.Definition != fact.Definition)
            .Select(fact => held.ContainsKey((fact.Kind, fact.Table, fact.Name)) ? $"changed: {fact.Described}" : $"removed: {fact.Described}")
            .Concat(latest
                .Where(fact => fact.CanRefuseAWrite && tables.Contains(fact.Table) && !known.Contains((fact.Kind, fact.Table, fact.Name)))
                .Select(fact => $"can refuse a write that worked: {fact.Described}"))
            .ToList();
    }

    private string Described => Table.Length == 0 ? $"{Kind} {Name}" : $"{Kind} {Name} of {Table}";
}
