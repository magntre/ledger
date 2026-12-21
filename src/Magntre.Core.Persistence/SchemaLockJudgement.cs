namespace Magntre.Core.Persistence;

internal static class SchemaLockJudgement
{
    private const string JournalMigration = "20261221010506_CreateJournal";

    private static readonly string[] JournalTableNames = ["accounts", "entries", "lines"];

    private const string TriggerFunctionSettings = "search_path=pg_catalog, public, pg_temp";

    private sealed record ExpectedTrigger(string Table, string Name, string Function, bool Before, bool Deferred, string Events, string SourceHash);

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

    public static IReadOnlyList<string> Triggers(
        IReadOnlyList<TableFacts> tables,
        IReadOnlyList<TriggerFacts> triggers,
        IReadOnlyCollection<string> applied)
    {
        var refusals = new List<string>();
        if (!applied.Contains(JournalMigration))
        {
            return refusals;
        }

        var missingTables = JournalTableNames.Except(tables.Select(table => table.Name)).ToList();
        refusals.AddRange(missingTables.Select(MissingTable));

        foreach (var expected in ExpectedTriggers.Where(expected => !missingTables.Contains(expected.Table)))
        {
            var found = triggers.FirstOrDefault(trigger => trigger.Table == expected.Table && trigger.Name == expected.Name);
            var name = $"trigger {expected.Name} on table {expected.Table}";
            if (found is null)
            {
                refusals.Add($"{name} is missing; the table owner, which is the migration role, has to recreate it using its definition in migration {JournalMigration}, because migrate does not recreate it when the migration history matches");
            }
            else if (found.State is not ('O' or 'A'))
            {
                refusals.Add($"{name} is not enabled (state '{found.State}'); run ALTER TABLE {expected.Table} ENABLE TRIGGER {expected.Name}, as the table owner, which is the migration role");
            }
            else if (FoundShape(found) != ExpectedShape(expected))
            {
                refusals.Add($"{name} is not the trigger this build installed: it must be {ExpectedShape(expected)}, and it is {FoundShape(found)}; the table owner has to drop it and recreate it using its definition in migration {JournalMigration}");
            }
            else
            {
                var differences = new List<string>();
                if (found.Function != expected.Function)
                {
                    differences.Add($"function, it runs {found.Function}()");
                }

                if (found.SourceHash != expected.SourceHash)
                {
                    differences.Add("body");
                }

                if (found.SecurityDefiner)
                {
                    differences.Add("security mode (SECURITY DEFINER)");
                }

                if (found.Settings != TriggerFunctionSettings)
                {
                    differences.Add($"search_path or settings ('{found.Settings}')");
                }

                if (differences.Count > 0)
                {
                    refusals.Add($"{name} does not run the {expected.Function}() this build installed (differs in: {string.Join(", ", differences)}); the table owner has to restore it using its definition in migration {JournalMigration}");
                }
            }
        }

        return refusals;
    }

    private static string MissingTable(string table) =>
        $"table {table} is missing although migration {JournalMigration} is applied; migrate cannot recreate it, so restore the database from a backup";

    private static string ExpectedShape(ExpectedTrigger expected) =>
        Shape(expected.Before, expected.Events, forEachRow: true, deferrable: expected.Deferred, initiallyDeferred: expected.Deferred, hasCondition: false);

    private static string FoundShape(TriggerFacts found) =>
        Shape(found.Before, found.Events, found.ForEachRow, found.Deferrable, found.InitiallyDeferred, found.HasCondition);

    private static string Shape(bool before, string events, bool forEachRow, bool deferrable, bool initiallyDeferred, bool hasCondition) =>
        $"{(before ? "BEFORE" : "AFTER")} {events}, {(forEachRow ? "for each row" : "for each statement")}, "
        + $"{(deferrable ? "deferrable" : "not deferrable")}, {(initiallyDeferred ? "deferred to commit" : "not deferred to commit")}, "
        + (hasCondition ? "with a WHEN condition" : "with no WHEN condition");

    private static readonly ExpectedTrigger[] ExpectedTriggers =
    [
        new(
            Table: "entries",
            Name: "entry_balanced",
            Function: "check_entry_balanced",
            Before: false,
            Deferred: true,
            Events: "INSERT",
            SourceHash: "05a32f452a3fe0db4ca7a81083d5ca24b7b0ec488fa41e180b7f01c1c50fca78"),
        new(
            Table: "entries",
            Name: "entry_transaction_id",
            Function: "stamp_entry_transaction",
            Before: true,
            Deferred: false,
            Events: "INSERT",
            SourceHash: "e08f1bee3da33ea34754c80ddd944c87bb5324cd95c570b1881217dd1c3735a9"),
        new(
            Table: "lines",
            Name: "line_in_entry_transaction",
            Function: "check_line_belongs_to_new_entry",
            Before: true,
            Deferred: false,
            Events: "INSERT",
            SourceHash: "3e12fdf190c95bea452b847948ab5601256b5ebf87f0b0b2a0d48d5430d70bb1"),
    ];

    private static string Describe(IReadOnlyCollection<string> ids) =>
        ids.Count == 0 ? "no migrations" : $"{ids.Count} ({string.Join(", ", ids)})";
}
