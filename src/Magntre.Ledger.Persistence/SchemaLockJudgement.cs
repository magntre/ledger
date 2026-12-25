namespace Magntre.Ledger.Persistence;

internal static class SchemaLockJudgement
{
    private const string JournalMigration = "20261221010506_CreateJournal";

    private const string AppendOnlyMigration = "20261221041635_RejectJournalChanges";

    private const string LocksMigration = "20261221200443_CreateLedgerLocks";

    private const string LineDateMigration = "20261221205034_StampLinePostingDate";

    private const string AmountMigration = "20261221221417_StoreLineAmountsIn128Bits";

    private const string BalanceRuleMigration = "20261221234353_CheckAccountBalanceRules";

    private const string ReversalMigration = "20261225043002_ReverseEntries";

    private sealed record ExpectedTable(string Name, string Migration);

    private static readonly ExpectedTable[] ExpectedTables =
    [
        new("accounts", JournalMigration),
        new("entries", JournalMigration),
        new("lines", JournalMigration),
        new("ledger_locks", LocksMigration),
    ];

    private const string TriggerFunctionSettings = "search_path=pg_catalog, public, pg_temp";

    private sealed record ExpectedTrigger(string Migration, string Table, string Name, string Function, bool Before, bool ForEachRow, bool Deferred, string Events, string SourceHash);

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
        var missingTables = ExpectedTables
            .Where(expected => applied.Contains(expected.Migration) && tables.All(table => table.Name != expected.Name))
            .ToList();
        refusals.AddRange(missingTables.Select(MissingTable));

        foreach (var expected in ExpectedTriggers.Where(expected => applied.Contains(expected.Migration) && missingTables.All(table => table.Name != expected.Table)))
        {
            var found = triggers.FirstOrDefault(trigger => trigger.Table == expected.Table && trigger.Name == expected.Name);
            var name = $"trigger {expected.Name} on table {expected.Table}";
            if (found is null)
            {
                refusals.Add($"{name} is missing; the table owner, which is the migration role, has to recreate it using its definition in migration {expected.Migration}, because migrate does not recreate it when the migration history matches");
            }
            else if (found.State is not ('O' or 'A'))
            {
                refusals.Add($"{name} is not enabled (state '{found.State}'); run ALTER TABLE {expected.Table} ENABLE TRIGGER {expected.Name}, as the table owner, which is the migration role");
            }
            else if (FoundShape(found) != ExpectedShape(expected))
            {
                refusals.Add($"{name} is not the trigger this build installed: it must be {ExpectedShape(expected)}, and it is {FoundShape(found)}; the table owner has to drop it and recreate it using its definition in migration {expected.Migration}");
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
                    refusals.Add($"{name} does not run the {expected.Function}() this build installed (differs in: {string.Join(", ", differences)}); the table owner has to restore it using its definition in migration {expected.Migration}");
                }
            }
        }

        return refusals;
    }

    private static string MissingTable(ExpectedTable table) =>
        $"table {table.Name} is missing although migration {table.Migration} is applied; migrate cannot recreate it, so restore the database from a backup";

    private static string ExpectedShape(ExpectedTrigger expected) =>
        Shape(expected.Before, expected.Events, forEachRow: expected.ForEachRow, deferrable: expected.Deferred, initiallyDeferred: expected.Deferred, hasCondition: false);

    private static string FoundShape(TriggerFacts found) =>
        Shape(found.Before, found.Events, found.ForEachRow, found.Deferrable, found.InitiallyDeferred, found.HasCondition);

    private static string Shape(bool before, string events, bool forEachRow, bool deferrable, bool initiallyDeferred, bool hasCondition) =>
        $"{(before ? "BEFORE" : "AFTER")} {events}, {(forEachRow ? "for each row" : "for each statement")}, "
        + $"{(deferrable ? "deferrable" : "not deferrable")}, {(initiallyDeferred ? "deferred to commit" : "not deferred to commit")}, "
        + (hasCondition ? "with a WHEN condition" : "with no WHEN condition");

    private static readonly ExpectedTrigger[] ExpectedTriggers =
    [
        new(
            Migration: AmountMigration,
            Table: "entries",
            Name: "entry_balanced",
            Function: "check_entry_balanced",
            Before: false,
            ForEachRow: true,
            Deferred: true,
            Events: "INSERT",
            SourceHash: "15b7ba5a051bbefd35b70a29f5aca68160dc99ec8d072377bf4595d0e1fb8353"),
        new(
            Migration: BalanceRuleMigration,
            Table: "entries",
            Name: "entry_keeps_balance_rules",
            Function: "check_account_balance_rules",
            Before: false,
            ForEachRow: true,
            Deferred: true,
            Events: "INSERT",
            SourceHash: "c438ab194a9b205ffb71a83f2bf394a702555428e064f62c20b6a1cf897087e0"),
        new(
            Migration: ReversalMigration,
            Table: "entries",
            Name: "entry_reversal_is_mirror",
            Function: "check_reversal",
            Before: false,
            ForEachRow: true,
            Deferred: true,
            Events: "INSERT",
            SourceHash: "d17a8e3e3c3700e6152fae6e8562b24830c9f392afa8abc6cdc5aa958562a829"),
        new(
            Migration: JournalMigration,
            Table: "entries",
            Name: "entry_transaction_id",
            Function: "stamp_entry_transaction",
            Before: true,
            ForEachRow: true,
            Deferred: false,
            Events: "INSERT",
            SourceHash: "e08f1bee3da33ea34754c80ddd944c87bb5324cd95c570b1881217dd1c3735a9"),
        new(
            Migration: LineDateMigration,
            Table: "lines",
            Name: "line_in_entry_transaction",
            Function: "stamp_line_from_entry",
            Before: true,
            ForEachRow: true,
            Deferred: false,
            Events: "INSERT",
            SourceHash: "41fd11ac87a89de9860dd44483b02ef97a23bdcaef23f43d0a58ef49c230ace4"),
        new(
            Migration: LocksMigration,
            Table: "entries",
            Name: "entry_period_is_open",
            Function: "check_period_is_open",
            Before: true,
            ForEachRow: true,
            Deferred: false,
            Events: "INSERT",
            SourceHash: "2746f14699c7a9c7332a1fc72c78e6b85a1c8130a4acac3aca6ab7933b21089d"),
        new(
            Migration: LocksMigration,
            Table: "ledger_locks",
            Name: "ledger_lock_moves_forward",
            Function: "check_lock_moves_forward",
            Before: true,
            ForEachRow: true,
            Deferred: false,
            Events: "INSERT",
            SourceHash: "390bec538f9fa1f114c048eb5ff8c9925a50a0cff6740134fed1fc767b126b57"),
        AppendOnly(AppendOnlyMigration, "entries", "entries_no_change", forEachRow: true, events: "DELETE,UPDATE"),
        AppendOnly(AppendOnlyMigration, "entries", "entries_no_truncate", forEachRow: false, events: "TRUNCATE"),
        AppendOnly(AppendOnlyMigration, "lines", "lines_no_change", forEachRow: true, events: "DELETE,UPDATE"),
        AppendOnly(AppendOnlyMigration, "lines", "lines_no_truncate", forEachRow: false, events: "TRUNCATE"),
        AppendOnly(LocksMigration, "ledger_locks", "ledger_locks_no_change", forEachRow: true, events: "DELETE,UPDATE"),
        AppendOnly(LocksMigration, "ledger_locks", "ledger_locks_no_truncate", forEachRow: false, events: "TRUNCATE"),
    ];

    private static ExpectedTrigger AppendOnly(string migration, string table, string name, bool forEachRow, string events) =>
        new(
            Migration: migration,
            Table: table,
            Name: name,
            Function: "reject_journal_change",
            Before: true,
            ForEachRow: forEachRow,
            Deferred: false,
            Events: events,
            SourceHash: "1f72fc5a8f2df510cd604b6d46ec9e95cbede11e701fba662e2c95331e1b4259");

    private static string Describe(IReadOnlyCollection<string> ids) =>
        ids.Count == 0 ? "no migrations" : $"{ids.Count} ({string.Join(", ", ids)})";
}
