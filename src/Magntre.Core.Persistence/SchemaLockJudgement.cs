namespace Magntre.Core.Persistence;

internal static class SchemaLockJudgement
{
    public static string? History(IReadOnlyCollection<string> applied, IReadOnlyCollection<string> compiled)
    {
        var history = MigrationHistory.Compare(applied, compiled);
        if (history.Unknown.Count == 0 && history.Missing.Count == 0)
        {
            return null;
        }

        var reasons = new List<string>();
        if (history.Unknown.Count > 0)
        {
            reasons.Add($"the database is ahead of this build: it holds {string.Join(", ", history.Unknown)}, which this build does not contain, so start the build that matches the database");
        }

        if (history.Missing.Count > 0)
        {
            reasons.Add($"the database is behind this build: it lacks {string.Join(", ", history.Missing)}, so run migrate");
        }

        return $"{string.Join("; ", reasons)}. This build contains {Describe(compiled)}; the database has applied {Describe(applied)}.";
    }

    public static IReadOnlyList<string> Catalog(IReadOnlyList<TableFacts> tables, IReadOnlyList<FunctionFacts> functions)
    {
        var refusals = new List<string>();
        foreach (var table in tables)
        {
            if (!table.RowLevelSecurityEnabled)
            {
                refusals.Add($"row-level security is off on table {table.Name}");
            }

            if (!table.RowLevelSecurityForced)
            {
                refusals.Add($"row-level security is not forced on table {table.Name}, so its owner is not subject to it");
            }

            if (!table.HasTenantColumn)
            {
                refusals.Add($"table {table.Name} has no tenant_id column");
            }

            if (table.PolicyCount != 1 || table.TenantPolicyCount != 1)
            {
                refusals.Add($"table {table.Name} must have exactly the one tenant policy for all commands, and has {table.PolicyCount} polic{(table.PolicyCount == 1 ? "y" : "ies")} of which {table.TenantPolicyCount} match it");
            }
        }

        if (tables.Count > 0 && functions.Count == 0)
        {
            refusals.Add($"function {SchemaCatalog.TenantFunction}() is missing");
        }

        if (functions.Any(function => function.SecurityDefiner))
        {
            refusals.Add($"function {SchemaCatalog.TenantFunction}() is SECURITY DEFINER");
        }

        return refusals;
    }

    private static string Describe(IReadOnlyCollection<string> ids) =>
        ids.Count == 0 ? "no migrations" : $"{ids.Count} ({string.Join(", ", ids)})";
}
