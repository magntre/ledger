namespace Magntre.Ledger.Persistence.Tests;

public sealed class SchemaLockTriggerJudgementTests
{
    private const string BalancedHash = "15b7ba5a051bbefd35b70a29f5aca68160dc99ec8d072377bf4595d0e1fb8353";
    private const string StampHash = "e08f1bee3da33ea34754c80ddd944c87bb5324cd95c570b1881217dd1c3735a9";
    private const string LineHash = "41fd11ac87a89de9860dd44483b02ef97a23bdcaef23f43d0a58ef49c230ace4";
    private const string PeriodHash = "2746f14699c7a9c7332a1fc72c78e6b85a1c8130a4acac3aca6ab7933b21089d";
    private const string ForwardHash = "390bec538f9fa1f114c048eb5ff8c9925a50a0cff6740134fed1fc767b126b57";
    private const string BalanceRulesHash = "c438ab194a9b205ffb71a83f2bf394a702555428e064f62c20b6a1cf897087e0";
    private const string RejectHash = "1f72fc5a8f2df510cd604b6d46ec9e95cbede11e701fba662e2c95331e1b4259";

    private static readonly string[] Applied = ["20261218212502_CreateLedgers", "20261221010506_CreateJournal", "20261221205034_StampLinePostingDate", "20261221221417_StoreLineAmountsIn128Bits"];

    private static readonly string[] AppliedWithLocks = [.. Applied, "20261221041635_RejectJournalChanges", "20261221200443_CreateLedgerLocks"];

    private static readonly string[] AppliedWithBalanceRules = [.. Applied, "20261221234353_CheckAccountBalanceRules"];

    private static readonly string[] AppliedWithAppendOnly = [.. Applied, "20261221041635_RejectJournalChanges"];

    private const string Settings = "search_path=pg_catalog, public, pg_temp";

    private static readonly TableFacts[] JournalTables = [Table("accounts"), Table("entries"), Table("lines")];

    private static void AssertRefusedFor(TriggerFacts broken, string expected)
    {
        var refusal = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [broken, Line(), Stamp()], Applied));

        Assert.Contains(expected, refusal, StringComparison.Ordinal);
    }

    private static TableFacts Table(string name) => new(name, true, true, true, 1, 1);

    private static TriggerFacts Balanced(
        char state = 'O',
        bool row = true,
        bool before = false,
        string events = "INSERT",
        bool deferred = true,
        bool? initiallyDeferred = null,
        bool condition = false,
        string function = "check_entry_balanced",
        string hash = BalancedHash,
        bool securityDefiner = false,
        string settings = Settings) =>
        new("entries", "entry_balanced", function, state, row, before, events, deferred, initiallyDeferred ?? deferred, condition, hash, securityDefiner, settings);

    private static TriggerFacts Stamp(
        char state = 'O',
        string hash = StampHash,
        bool before = true,
        bool row = true) =>
        new("entries", "entry_transaction_id", "stamp_entry_transaction", state, row, before, "INSERT", false, false, false, hash, false, Settings);

    private static TriggerFacts Line(
        char state = 'O',
        bool before = true,
        string function = "stamp_line_from_entry",
        string hash = LineHash,
        bool securityDefiner = false,
        string settings = Settings,
        string events = "INSERT",
        bool deferred = false) =>
        new("lines", "line_in_entry_transaction", function, state, true, before, events, deferred, deferred, false, hash, securityDefiner, settings);

    private static TriggerFacts Reject(
        string table,
        string name,
        bool row,
        string events,
        char state = 'O',
        bool before = true,
        string hash = RejectHash) =>
        new(table, name, "reject_journal_change", state, row, before, events, false, false, false, hash, false, Settings);

    private static TriggerFacts[] AppendOnly() =>
    [
        Reject("entries", "entries_no_change", row: true, "DELETE,UPDATE"),
        Reject("entries", "entries_no_truncate", row: false, "TRUNCATE"),
        Reject("lines", "lines_no_change", row: true, "DELETE,UPDATE"),
        Reject("lines", "lines_no_truncate", row: false, "TRUNCATE"),
    ];

    private static IReadOnlyList<string> RefusalsWith(params TriggerFacts[] changed)
    {
        var names = changed.Select(trigger => trigger.Name).ToHashSet();
        TriggerFacts[] all = [Balanced(), Line(), Stamp(), .. AppendOnly().Where(trigger => !names.Contains(trigger.Name))];
        return SchemaLockJudgement.Triggers(JournalTables, [.. all, .. changed], AppliedWithAppendOnly);
    }

    [Fact]
    public void The_append_only_triggers_this_build_installs_are_accepted() =>
        Assert.Empty(RefusalsWith());

    [Fact]
    public void A_database_that_has_not_applied_the_append_only_migration_needs_no_such_triggers() =>
        Assert.Empty(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(), Stamp()], Applied));

    [Theory]
    [InlineData("entries_no_change", "entries")]
    [InlineData("entries_no_truncate", "entries")]
    [InlineData("lines_no_change", "lines")]
    [InlineData("lines_no_truncate", "lines")]
    public void A_missing_append_only_trigger_is_refused_and_names_its_migration(string missing, string table)
    {
        TriggerFacts[] present = [Balanced(), Line(), Stamp(), .. AppendOnly().Where(trigger => trigger.Name != missing)];

        var refusal = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, present, AppliedWithAppendOnly));

        Assert.Contains($"trigger {missing} on table {table} is missing", refusal, StringComparison.Ordinal);
        Assert.Contains("using its definition in migration 20261221041635_RejectJournalChanges", refusal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("entries_no_change", "DELETE,UPDATE", true, "entries")]
    [InlineData("entries_no_truncate", "TRUNCATE", false, "entries")]
    [InlineData("lines_no_change", "DELETE,UPDATE", true, "lines")]
    [InlineData("lines_no_truncate", "TRUNCATE", false, "lines")]
    public void A_disabled_append_only_trigger_is_refused(string name, string events, bool row, string table)
    {
        var refusal = Assert.Single(RefusalsWith(Reject(table, name, row, events, state: 'D')));

        Assert.Contains($"trigger {name} on table {table} is not enabled", refusal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("INSERT,UPDATE", true, true, "it must be BEFORE DELETE,UPDATE, for each row", "and it is BEFORE INSERT,UPDATE, for each row")]
    [InlineData("UPDATE", true, true, "it must be BEFORE DELETE,UPDATE, for each row", "and it is BEFORE UPDATE, for each row")]
    [InlineData("DELETE,UPDATE", false, true, "it must be BEFORE DELETE,UPDATE, for each row", "and it is BEFORE DELETE,UPDATE, for each statement")]
    [InlineData("DELETE,UPDATE", true, false, "it must be BEFORE DELETE,UPDATE, for each row", "and it is AFTER DELETE,UPDATE, for each row")]
    public void A_change_trigger_of_another_shape_is_refused(string events, bool row, bool before, string expected, string found)
    {
        var refusal = Assert.Single(RefusalsWith(Reject("entries", "entries_no_change", row, events, before: before)));

        Assert.Contains(expected, refusal, StringComparison.Ordinal);
        Assert.Contains(found, refusal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("TRUNCATE", false, "and it is AFTER TRUNCATE, for each statement")]
    [InlineData("DELETE,TRUNCATE", true, "and it is BEFORE DELETE,TRUNCATE, for each statement")]
    public void A_truncate_trigger_of_another_shape_is_refused(string events, bool before, string found)
    {
        var refusal = Assert.Single(RefusalsWith(Reject("lines", "lines_no_truncate", row: false, events, before: before)));

        Assert.Contains("it must be BEFORE TRUNCATE, for each statement", refusal, StringComparison.Ordinal);
        Assert.Contains(found, refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_change_trigger_limited_to_some_columns_is_refused()
    {
        var refusal = Assert.Single(RefusalsWith(Reject("entries", "entries_no_change", row: true, "DELETE,UPDATE OF columns")));

        Assert.Contains("and it is BEFORE DELETE,UPDATE OF columns, for each row", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void An_append_only_function_with_another_body_is_refused()
    {
        var refusal = Assert.Single(RefusalsWith(Reject("lines", "lines_no_change", row: true, "DELETE,UPDATE", hash: new string('0', 64))));

        Assert.Contains("does not run the reject_journal_change() this build installed (differs in: body)", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void The_triggers_this_build_installs_are_accepted() =>
        Assert.Empty(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(), Stamp()], Applied));

    [Fact]
    public void A_database_that_has_not_applied_the_journal_migration_needs_no_triggers() =>
        Assert.Empty(SchemaLockJudgement.Triggers([Table("ledgers")], [], ["20261218212502_CreateLedgers"]));

    [Theory]
    [InlineData("entries")]
    [InlineData("lines")]
    [InlineData("accounts")]
    public void A_journal_table_that_is_gone_is_refused_once_the_migration_is_applied(string missing)
    {
        var tables = JournalTables.Where(table => table.Name != missing).ToList();

        var refusals = SchemaLockJudgement.Triggers(tables, [Balanced(), Line(), Stamp()], Applied);

        var refusal = Assert.Single(refusals);
        Assert.Equal($"table {missing} is missing although migration 20261221010506_CreateJournal is applied; migrate cannot recreate it, so restore the database from a backup", refusal);
    }

    [Fact]
    public void A_further_trigger_on_a_journal_table_is_not_looked_at()
    {
        var other = new TriggerFacts("lines", "rewrite_amount", "rewrite", 'O', true, true, "INSERT", false, false, false, "h", false, "");

        Assert.Empty(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(), other, Stamp()], Applied));
    }

    [Fact]
    public void A_stamping_trigger_that_is_disabled_or_has_another_body_is_refused()
    {
        var disabled = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(), Stamp(state: 'D')], Applied));
        var replaced = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(), Stamp(hash: new string('0', 64))], Applied));

        Assert.Contains("trigger entry_transaction_id on table entries is not enabled", disabled, StringComparison.Ordinal);
        Assert.Contains("the stamp_entry_transaction() this build installed (differs in: body)", replaced, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, true, "it must be BEFORE INSERT, for each row", "and it is AFTER INSERT, for each row")]
    [InlineData(true, false, "it must be BEFORE INSERT, for each row", "and it is BEFORE INSERT, for each statement")]
    public void A_stamping_trigger_of_another_shape_is_refused(bool before, bool row, string expected, string found)
    {
        var refusal = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(), Stamp(before: before, row: row)], Applied));

        Assert.Contains(expected, refusal, StringComparison.Ordinal);
        Assert.Contains(found, refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_trigger_of_the_right_name_on_another_table_does_not_count()
    {
        var onTheWrongTable = new TriggerFacts("lines", "entry_balanced", "check_entry_balanced", 'O', true, false, "INSERT", true, true, false, BalancedHash, false, Settings);

        var refusal = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [onTheWrongTable, Line(), Stamp()], Applied));

        Assert.Contains("trigger entry_balanced on table entries is missing", refusal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("entry_balanced", "entries", "20261221221417_StoreLineAmountsIn128Bits")]
    [InlineData("entry_transaction_id", "entries", "20261221010506_CreateJournal")]
    [InlineData("line_in_entry_transaction", "lines", "20261221205034_StampLinePostingDate")]
    public void A_missing_trigger_is_refused_and_says_the_owner_has_to_recreate_it(string missing, string table, string migration)
    {
        TriggerFacts[] all = [Balanced(), Line(), Stamp()];

        var refusals = SchemaLockJudgement.Triggers(JournalTables, all.Where(trigger => trigger.Name != missing).ToList(), Applied);

        var refusal = Assert.Single(refusals);
        Assert.Contains($"trigger {missing} on table {table} is missing", refusal, StringComparison.Ordinal);
        Assert.Contains($"the table owner, which is the migration role, has to recreate it using its definition in migration {migration}", refusal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData('D')]
    [InlineData('R')]
    public void A_trigger_that_is_not_enabled_is_refused_with_the_command_that_fixes_it(char state)
    {
        var refusal = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(state: state), Line(), Stamp()], Applied));

        Assert.Contains($"is not enabled (state '{state}')", refusal, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE entries ENABLE TRIGGER entry_balanced", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_balance_trigger_that_is_not_deferred_is_refused() =>
        AssertRefusedFor(Balanced(deferred: false), "it is AFTER INSERT, for each row, not deferrable, not deferred to commit");

    [Fact]
    public void A_balance_trigger_that_is_deferrable_but_not_initially_deferred_is_refused() =>
        AssertRefusedFor(Balanced(initiallyDeferred: false), "it is AFTER INSERT, for each row, deferrable, not deferred to commit");

    [Fact]
    public void A_trigger_with_a_when_condition_is_refused() =>
        AssertRefusedFor(Balanced(condition: true), "with a WHEN condition");

    [Fact]
    public void A_balance_trigger_that_runs_per_statement_is_refused() =>
        AssertRefusedFor(Balanced(row: false), "it is AFTER INSERT, for each statement");

    [Fact]
    public void A_balance_trigger_on_other_events_is_refused() =>
        AssertRefusedFor(Balanced(events: "INSERT,UPDATE"), "it is AFTER INSERT,UPDATE");

    [Fact]
    public void A_line_trigger_that_runs_after_the_insert_is_refused()
    {
        var refusal = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(before: false), Stamp()], Applied));

        Assert.Contains("it must be BEFORE INSERT", refusal, StringComparison.Ordinal);
        Assert.Contains("and it is AFTER INSERT", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_trigger_running_another_function_is_refused() =>
        AssertRefusedFor(Balanced(function: "do_nothing"), "differs in: function, it runs do_nothing()");

    [Fact]
    public void A_function_with_a_body_this_build_did_not_install_is_refused()
    {
        var refusal = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(hash: new string('0', 64)), Line(), Stamp()], Applied));

        Assert.Contains("does not run the check_entry_balanced() this build installed (differs in: body)", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_trigger_that_also_fires_on_update_is_refused()
    {
        var refusal = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(events: "INSERT,UPDATE"), Stamp()], Applied));

        Assert.Contains("it must be BEFORE INSERT, for each row, not deferrable", refusal, StringComparison.Ordinal);
        Assert.Contains("and it is BEFORE INSERT,UPDATE", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_trigger_that_is_deferred_is_refused()
    {
        var refusal = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(deferred: true), Stamp()], Applied));

        Assert.Contains("and it is BEFORE INSERT, for each row, deferrable, deferred to commit", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_balance_trigger_that_runs_before_the_insert_is_refused() =>
        AssertRefusedFor(Balanced(before: true), "it is BEFORE INSERT");

    [Fact]
    public void A_line_function_with_another_body_is_refused()
    {
        var refusal = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(hash: new string('0', 64)), Stamp()], Applied));

        Assert.Contains("the stamp_line_from_entry() this build installed (differs in: body)", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_function_that_is_security_definer_or_loses_its_search_path_is_refused()
    {
        var refusals = SchemaLockJudgement.Triggers(
            JournalTables,
            [Balanced(), Line(securityDefiner: true, settings: string.Empty), Stamp()],
            Applied);

        var refusal = Assert.Single(refusals);
        Assert.Contains("differs in: security mode (SECURITY DEFINER), search_path or settings ('')", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_security_definer_function_is_refused() =>
        AssertRefusedFor(Balanced(securityDefiner: true), "differs in: security mode (SECURITY DEFINER)");

    [Theory]
    [InlineData("")]
    [InlineData("search_path=public")]
    [InlineData("search_path=pg_catalog, public")]
    [InlineData("search_path=pg_temp, pg_catalog, public")]
    [InlineData("search_path=pg_catalog, pg_temp, public")]
    public void A_function_without_the_pinned_search_path_is_refused(string settings)
    {
        var refusal = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(settings: settings), Line(), Stamp()], Applied));

        Assert.Contains($"differs in: search_path or settings ('{settings}')", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_broken_trigger_is_reported()
    {
        var refusals = SchemaLockJudgement.Triggers(JournalTables, [Balanced(state: 'D'), Line(state: 'D'), Stamp()], Applied);

        Assert.Equal(2, refusals.Count);
        Assert.Contains(refusals, refusal => refusal.Contains("trigger entry_balanced on table entries", StringComparison.Ordinal));
        Assert.Contains(refusals, refusal => refusal.Contains("trigger line_in_entry_transaction on table lines", StringComparison.Ordinal));
    }

    [Fact]
    public void A_trigger_on_update_of_listed_columns_is_decoded_as_such()
    {
        var facts = TriggerFacts.FromCatalog("t", "n", "f", 'O', 27, false, false, false, "h", false, "", hasColumnList: true);

        Assert.Equal("DELETE,UPDATE OF columns", facts.Events);
    }

    [Theory]
    [InlineData(7, true, true, "INSERT")]
    [InlineData(5, true, false, "INSERT")]
    [InlineData(4, false, false, "INSERT")]
    [InlineData(31, true, true, "INSERT,DELETE,UPDATE")]
    [InlineData(34, false, true, "TRUNCATE")]
    public void The_trigger_type_is_decoded_into_named_facts(int type, bool row, bool before, string events)
    {
        var facts = TriggerFacts.FromCatalog("t", "n", "f", 'O', type, false, false, false, "h", false, "", hasColumnList: false);

        Assert.Equal(row, facts.ForEachRow);
        Assert.Equal(before, facts.Before);
        Assert.Equal(events, facts.Events);
    }

    private static TriggerFacts[] LockTriggers(char periodState = 'O', string periodHash = PeriodHash, char forwardState = 'O', string forwardHash = ForwardHash) =>
    [
        new("entries", "entry_period_is_open", "check_period_is_open", periodState, true, true, "INSERT", false, false, false, periodHash, false, Settings),
        new("ledger_locks", "ledger_lock_moves_forward", "check_lock_moves_forward", forwardState, true, true, "INSERT", false, false, false, forwardHash, false, Settings),
        Reject("ledger_locks", "ledger_locks_no_change", row: true, "DELETE,UPDATE"),
        Reject("ledger_locks", "ledger_locks_no_truncate", row: false, "TRUNCATE"),
    ];

    private static IReadOnlyList<string> LockRefusals(IReadOnlyList<TableFacts> tables, TriggerFacts[] locks) =>
        SchemaLockJudgement.Triggers(tables, [Balanced(), Line(), Stamp(), .. AppendOnly(), .. locks], AppliedWithLocks);

    [Fact]
    public void The_lock_triggers_this_build_installs_are_accepted() =>
        Assert.Empty(LockRefusals([.. JournalTables, Table("ledger_locks")], LockTriggers()));

    [Fact]
    public void A_lock_table_that_is_gone_is_refused_with_the_migration_that_creates_it()
    {
        var refusal = Assert.Single(LockRefusals(JournalTables, [LockTriggers()[0]]));

        Assert.Equal("table ledger_locks is missing although migration 20261221200443_CreateLedgerLocks is applied; migrate cannot recreate it, so restore the database from a backup", refusal);
    }

    [Fact]
    public void A_period_trigger_that_is_disabled_is_refused()
    {
        var refusal = Assert.Single(LockRefusals([.. JournalTables, Table("ledger_locks")], LockTriggers(periodState: 'D')));

        Assert.Contains("trigger entry_period_is_open on table entries is not enabled", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_period_trigger_that_is_missing_is_refused()
    {
        var refusal = Assert.Single(LockRefusals([.. JournalTables, Table("ledger_locks")], [.. LockTriggers().Skip(1)]));

        Assert.Contains("trigger entry_period_is_open on table entries is missing", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_period_trigger_with_another_body_is_refused()
    {
        var refusal = Assert.Single(LockRefusals([.. JournalTables, Table("ledger_locks")], LockTriggers(periodHash: new string('0', 64))));

        Assert.Contains("the check_period_is_open() this build installed (differs in: body)", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_forward_only_trigger_that_is_disabled_is_refused()
    {
        var refusal = Assert.Single(LockRefusals([.. JournalTables, Table("ledger_locks")], LockTriggers(forwardState: 'D')));

        Assert.Contains("trigger ledger_lock_moves_forward on table ledger_locks is not enabled", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_forward_only_trigger_that_is_missing_or_has_another_body_is_refused()
    {
        var missing = Assert.Single(LockRefusals([.. JournalTables, Table("ledger_locks")], [.. LockTriggers().Where(trigger => trigger.Name != "ledger_lock_moves_forward")]));
        var replaced = Assert.Single(LockRefusals([.. JournalTables, Table("ledger_locks")], LockTriggers(forwardHash: new string('0', 64))));

        Assert.Contains("trigger ledger_lock_moves_forward on table ledger_locks is missing", missing, StringComparison.Ordinal);
        Assert.Contains("the check_lock_moves_forward() this build installed (differs in: body)", replaced, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("entry_balanced", "entries")]
    [InlineData("entry_transaction_id", "entries")]
    [InlineData("line_in_entry_transaction", "lines")]
    [InlineData("entries_no_change", "entries")]
    [InlineData("entries_no_truncate", "entries")]
    [InlineData("lines_no_change", "lines")]
    [InlineData("lines_no_truncate", "lines")]
    [InlineData("entry_period_is_open", "entries")]
    [InlineData("ledger_lock_moves_forward", "ledger_locks")]
    [InlineData("ledger_locks_no_change", "ledger_locks")]
    [InlineData("ledger_locks_no_truncate", "ledger_locks")]
    public void Every_trigger_this_build_installs_is_expected_by_the_check(string name, string table)
    {
        TriggerFacts[] installed = [Balanced(), Line(), Stamp(), .. AppendOnly(), .. LockTriggers()];
        var tables = JournalTables.Append(Table("ledger_locks")).ToList();

        Assert.Empty(SchemaLockJudgement.Triggers(tables, installed, AppliedWithLocks));
        var refusal = Assert.Single(SchemaLockJudgement.Triggers(tables, [.. installed.Where(trigger => trigger.Name != name)], AppliedWithLocks));

        Assert.Contains($"trigger {name} on table {table} is missing", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_database_that_has_not_applied_the_lock_migration_needs_no_lock_table_or_triggers() =>
        Assert.Empty(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(), Stamp(), .. AppendOnly()], AppliedWithAppendOnly));

    private static TriggerFacts BalanceRules(char state = 'O', string hash = BalanceRulesHash, bool deferred = true) =>
        new("entries", "entry_keeps_balance_rules", "check_account_balance_rules", state, true, false, "INSERT", deferred, deferred, false, hash, false, Settings);

    [Fact]
    public void The_balance_rule_trigger_this_build_installs_is_accepted() =>
        Assert.Empty(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(), Stamp(), BalanceRules()], AppliedWithBalanceRules));

    [Fact]
    public void A_balance_rule_trigger_that_is_missing_is_refused_with_the_migration_that_defines_it()
    {
        var refusal = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(), Stamp()], AppliedWithBalanceRules));

        Assert.Contains("trigger entry_keeps_balance_rules on table entries is missing", refusal, StringComparison.Ordinal);
        Assert.Contains("migration 20261221234353_CheckAccountBalanceRules", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_balance_rule_trigger_with_another_body_or_not_deferred_is_refused()
    {
        var body = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(), Stamp(), BalanceRules(hash: new string('0', 64))], AppliedWithBalanceRules));
        var immediate = Assert.Single(SchemaLockJudgement.Triggers(JournalTables, [Balanced(), Line(), Stamp(), BalanceRules(deferred: false)], AppliedWithBalanceRules));

        Assert.Contains("does not run the check_account_balance_rules()", body, StringComparison.Ordinal);
        Assert.Contains("trigger entry_keeps_balance_rules on table entries is not the trigger this build installed", immediate, StringComparison.Ordinal);
    }
}
