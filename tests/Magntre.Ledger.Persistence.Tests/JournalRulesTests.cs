using System.Globalization;
using System.Numerics;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public class JournalRulesTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    private const string CheckViolation = "23514";
    private const string ForeignKeyViolation = "23503";
    private const string UniqueViolation = "23505";
    private static readonly Int128 Largest = Int128.MaxValue;

    public static TheoryData<string> ServerAndMigrator() => new() { TestCluster.ServerRole, TestCluster.MigratorRole };

    [Theory]
    [MemberData(nameof(ServerAndMigrator))]
    public async Task BalancedEntry_Commits(string role)
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(role, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2));

        Assert.Null(outcome.Error);
    }

    [Theory]
    [InlineData("2026-12-19", 2, 100, null)]
    [InlineData("2026-12-19", 1, 100, "reversal_mirrors_reversed")]
    [InlineData("2026-12-19", 2, 99, "reversal_mirrors_reversed")]
    [InlineData("2026-12-18", 2, 100, "reversal_not_before_reversed")]
    public async Task ReversingEntry_CommitsOnlyAsAMirrorNotDatedEarlier(string posted, int sideOfFirstAccount, int amount, string? refusedBy)
    {
        var seed = await SeedAsync();
        var (entry, reversal) = (Guid.NewGuid(), Guid.NewGuid());
        var reversing = $"INSERT INTO entries (tenant_id, ledger_id, id, external_id, posting_date, created_at, created_by, reverses_entry_id) VALUES ('{seed.Tenant}', '{seed.Ledger}', '{reversal}', 'b', '{posted}', now(), 'seed', '{entry}')";

        var outcome = await RunAsync(
            TestCluster.ServerRole,
            seed.Tenant,
            commit: true,
            Entry(seed, entry, "a"),
            Line(seed, entry, 0, seed.Account, 100, "USD", 1),
            Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2),
            reversing,
            Line(seed, reversal, 0, seed.Account, amount, "USD", sideOfFirstAccount),
            Line(seed, reversal, 1, seed.OtherAccount, amount, "USD", 3 - sideOfFirstAccount));

        Assert.Equal(refusedBy, outcome.Error?.ConstraintName);
    }

    [Fact]
    public async Task ReversingEntry_ThatJoinsTwoLinesOfTheReversedOneIntoOne_IsRejected()
    {
        var seed = await SeedAsync();
        var (entry, reversal) = (Guid.NewGuid(), Guid.NewGuid());

        var outcome = await RunAsync(
            TestCluster.ServerRole,
            seed.Tenant,
            commit: true,
            Entry(seed, entry, "a"),
            Line(seed, entry, 0, seed.Account, 50, "USD", 1),
            Line(seed, entry, 1, seed.Account, 50, "USD", 1),
            Line(seed, entry, 2, seed.OtherAccount, 100, "USD", 2),
            $"INSERT INTO entries (tenant_id, ledger_id, id, external_id, posting_date, created_at, created_by, reverses_entry_id) VALUES ('{seed.Tenant}', '{seed.Ledger}', '{reversal}', 'b', '2026-12-19', now(), 'seed', '{entry}')",
            Line(seed, reversal, 0, seed.Account, 100, "USD", 2),
            Line(seed, reversal, 1, seed.OtherAccount, 100, "USD", 1));

        Assert.Equal("reversal_mirrors_reversed", outcome.Error?.ConstraintName);
    }

    [Theory]
    [InlineData(true, "ck_entries_reverses_another")]
    [InlineData(false, "FK_entries_entries_tenant_id_ledger_id_reverses_entry_id")]
    public async Task EntryNamingItselfOrNoEntryAsReversed_IsRejected(bool itself, string refusedBy)
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(
            TestCluster.ServerRole,
            seed.Tenant,
            commit: true,
            $"INSERT INTO entries (tenant_id, ledger_id, id, external_id, posting_date, created_at, created_by, reverses_entry_id) VALUES ('{seed.Tenant}', '{seed.Ledger}', '{entry}', 'a', '2026-12-19', now(), 'seed', '{(itself ? entry : Guid.NewGuid())}')");

        Assert.Equal(refusedBy, outcome.Error?.ConstraintName);
    }

    [Fact]
    public async Task TwoEntriesInOneTransaction_AreBalancedOneByOne()
    {
        var seed = await SeedAsync();
        var debitOnly = Guid.NewGuid();
        var creditOnly = Guid.NewGuid();

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, Entry(seed, debitOnly, "a"), Line(seed, debitOnly, 0, seed.Account, 100, "USD", 1), Entry(seed, creditOnly, "b"), Line(seed, creditOnly, 0, seed.OtherAccount, 100, "USD", 2));

        Assert.NotNull(outcome.Error);
        Assert.Equal(CheckViolation, outcome.Error.SqlState);
        Assert.Equal("entry_balanced", outcome.Error.ConstraintName);
    }

    [Fact]
    public async Task LineCarryingAnotherTenantsId_IsRejectedByTheTriggerWhileItIsOn()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: false, Entry(seed, entry, "a"), Line(seed with { Tenant = seed.ForeignTenant }, entry, 0, seed.ForeignAccount, 100, "USD", 1));

        AssertRejected(outcome, atStep: 1, CheckViolation, "line_in_entry_transaction");
    }

    [Fact]
    public async Task LineOfAnotherTenant_IsRejectedByThePolicyWhenTheTriggerIsOff()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(
            TestCluster.MigratorRole,
            seed.Tenant,
            commit: false,
            Entry(seed, entry, "a"),
            "ALTER TABLE lines DISABLE TRIGGER line_in_entry_transaction",
            Line(seed with { Tenant = seed.ForeignTenant }, entry, 0, seed.ForeignAccount, 100, "USD", 1, withDate: true));

        Assert.NotNull(outcome.Error);
        Assert.Equal(2, outcome.Step);
        Assert.Equal("42501", outcome.Error.SqlState);
    }

    [Fact]
    public async Task TransactionIdSuppliedByTheCaller_IsOverwrittenByTheDatabase()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        var forged = EntryStampedAs(seed, entry, "a", "'12345'");

        var stampIsTheCurrentTransaction = $"DO $$ BEGIN IF (SELECT transaction_id FROM entries WHERE id = '{entry}') <> pg_current_xact_id() THEN RAISE EXCEPTION 'not stamped'; END IF; END $$";

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, forged, Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2), stampIsTheCurrentTransaction);

        Assert.Null(outcome.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostingDateOfALine_IsTheDateOfItsEntry_WhateverTheCallerSends(bool callerSendsADate)
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        var forged = $"INSERT INTO lines (tenant_id, ledger_id, entry_id, position, account_id, amount, currency, side, posting_date) VALUES ('{seed.Tenant}', '{seed.Ledger}', '{entry}', 1, '{seed.OtherAccount}', 100, 'USD', 2, '1999-01-01')";
        var second = callerSendsADate ? forged : Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2);
        var entryDatedTheTwentieth = Entry(seed, entry, "a").Replace("2026-12-19", "2026-12-20", StringComparison.Ordinal);
        var everyLineCarriesTheEntrysDate = $"DO $$ BEGIN IF (SELECT count(*) FROM lines WHERE entry_id = '{entry}' AND posting_date = '2026-12-20') <> 2 THEN RAISE EXCEPTION 'not stamped'; END IF; END $$";

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, entryDatedTheTwentieth, Line(seed, entry, 0, seed.Account, 100, "USD", 1), second, everyLineCarriesTheEntrysDate);

        Assert.Null(outcome.Error);
    }

    [Fact]
    public async Task EntryWhoseTransactionIdDiffersOnlyInTheHighBits_IsNotTheCurrentTransactions()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        var sameLowBits = EntryStampedAs(seed, entry, "a", "((pg_current_xact_id()::text::bigint) + 4294967296)::text::xid8");

        var outcome = await RunAsync(
            TestCluster.MigratorRole,
            seed.Tenant,
            commit: false,
            "ALTER TABLE entries DISABLE TRIGGER entry_transaction_id",
            sameLowBits,
            Line(seed, entry, 0, seed.Account, 100, "USD", 1));

        AssertRejected(outcome, atStep: 2, CheckViolation, "line_in_entry_transaction");
    }

    [Fact]
    public async Task EntryAndLinesWrittenAcrossASavepoint_Commit()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, "SAVEPOINT written", Entry(seed, entry, "a"), "RELEASE SAVEPOINT written", "SAVEPOINT lines", Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2), "RELEASE SAVEPOINT lines");

        Assert.Null(outcome.Error);
    }

    [Fact]
    public async Task EntryWithOneCurrencyBalancedAndAnotherNot_IsRejectedAtCommit()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2), Line(seed, entry, 2, seed.Account, 7, "NZD", 1));

        AssertRejected(outcome, atStep: 4, CheckViolation, "entry_balanced");
    }

    [Fact]
    public async Task EntryBalancedInEachOfTwoCurrencies_Commits()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2), Line(seed, entry, 2, seed.Account, 7, "NZD", 2), Line(seed, entry, 3, seed.OtherAccount, 7, "NZD", 1));

        Assert.Null(outcome.Error);
    }

    [Theory]
    [MemberData(nameof(ServerAndMigrator))]
    public async Task EntryWithoutLines_IsRejectedAtCommit(string role)
    {
        var seed = await SeedAsync();

        var outcome = await RunAsync(role, seed.Tenant, commit: true, Entry(seed, Guid.NewGuid(), "a"));

        AssertRejected(outcome, atStep: 1, CheckViolation, "entry_has_lines");
    }

    [Theory]
    [MemberData(nameof(ServerAndMigrator))]
    public async Task UnbalancedEntry_IsRejectedAtCommit(string role)
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(role, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, 90, "USD", 2));

        AssertRejected(outcome, atStep: 3, CheckViolation, "entry_balanced");
    }

    [Fact]
    public async Task EntryBalancedOnlyAcrossCurrencies_IsRejectedAtCommit()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, 100, "NZD", 2));

        AssertRejected(outcome, atStep: 3, CheckViolation, "entry_balanced");
    }

    [Fact]
    public async Task BothSidesReachingMoreThanTheLargestAmount_IsRejectedAtCommitAsTooLarge()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        var half = (Largest / 2) + 1;

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, half, "USD", 1), Line(seed, entry, 1, seed.Account, half, "USD", 1), Line(seed, entry, 2, seed.OtherAccount, half, "USD", 2), Line(seed, entry, 3, seed.OtherAccount, half, "USD", 2));

        AssertRejected(outcome, atStep: 5, CheckViolation, "entry_totals_fit");
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public async Task OneSideReachingMoreThanTheLargestAmount_IsRejectedAtCommitAsTooLarge(int overflowingSide, int otherSide)
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        var half = (Largest / 2) + 1;

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, half, "USD", overflowingSide), Line(seed, entry, 1, seed.Account, half, "USD", overflowingSide), Line(seed, entry, 2, seed.OtherAccount, Largest, "USD", otherSide));

        AssertRejected(outcome, atStep: 4, CheckViolation, "entry_totals_fit");
    }

    [Fact]
    public async Task BothSidesExactlyAtTheLargestAmount_Commit()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, Largest, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, Largest, "USD", 2));

        Assert.Null(outcome.Error);
    }

    [Theory]
    [MemberData(nameof(ServerAndMigrator))]
    public async Task LineAddedToAnEntryOfAnEarlierTransaction_IsRejected(string role)
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        Assert.Null((await RunAsync(role, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2))).Error);

        var outcome = await RunAsync(role, seed.Tenant, commit: true, Line(seed, entry, 2, seed.Account, 5, "USD", 1));

        AssertRejected(outcome, atStep: 0, CheckViolation, "line_in_entry_transaction");
    }

    [Theory]
    [MemberData(nameof(ServerAndMigrator))]
    public async Task LineOfAnEntryThatDoesNotExist_IsRejectedByTheTrigger(string role)
    {
        var seed = await SeedAsync();

        var outcome = await RunAsync(role, seed.Tenant, commit: false, Line(seed, Guid.NewGuid(), 0, seed.Account, 100, "USD", 1));

        AssertRejected(outcome, atStep: 0, CheckViolation, "line_in_entry_transaction");
    }

    [Fact]
    public async Task LineOfAnEntryOfAnotherTenant_IsRejectedByTheTrigger()
    {
        var seed = await SeedAsync();
        var foreignEntry = Guid.NewGuid();
        await using (var connection = await database.OpenAsync())
        {
            var foreign = seed with { Tenant = seed.ForeignTenant, Ledger = seed.ForeignLedger };
            await using var insert = new NpgsqlCommand(
                $"{Entry(foreign, foreignEntry, "a")}; {Line(foreign, foreignEntry, 0, seed.ForeignAccount, 5, "USD", 1)}; {Line(foreign, foreignEntry, 1, seed.ForeignAccount, 5, "USD", 2)}",
                connection);
            await insert.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: false, Line(seed, foreignEntry, 0, seed.Account, 100, "USD", 1));

        AssertRejected(outcome, atStep: 0, CheckViolation, "line_in_entry_transaction");
    }

    [Fact]
    public async Task LineInAnotherLedgerThanItsEntry_IsRejectedByTheTriggerWhileItIsOn()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        var otherLedgerLine = Line(seed with { Ledger = seed.OtherLedger }, entry, 0, seed.AccountInOtherLedger, 100, "USD", 1);

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: false, Entry(seed, entry, "a"), otherLedgerLine);

        AssertRejected(outcome, atStep: 1, CheckViolation, "line_in_entry_transaction");
    }

    [Fact]
    public async Task LineInAnotherLedgerThanItsEntry_IsRejectedByTheForeignKey()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        var otherLedgerLine = Line(seed with { Ledger = seed.OtherLedger }, entry, 0, seed.AccountInOtherLedger, 100, "USD", 1, withDate: true);

        var outcome = await RunAsync(
            TestCluster.MigratorRole,
            seed.Tenant,
            commit: false,
            Entry(seed, entry, "a"),
            "ALTER TABLE lines DISABLE TRIGGER line_in_entry_transaction",
            otherLedgerLine);

        AssertRejected(outcome, atStep: 2, ForeignKeyViolation, "FK_lines_entries_tenant_id_ledger_id_entry_id");
    }

    [Fact]
    public async Task SecondEntryWithTheSameExternalIdInOneLedger_IsRejected()
    {
        var seed = await SeedAsync();
        var outcome = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, Entry(seed, Guid.NewGuid(), "same"), Entry(seed, Guid.NewGuid(), "same"));

        AssertRejected(outcome, atStep: 1, UniqueViolation, "ux_entries_external_id");
    }

    [Fact]
    public async Task ExternalIdsDifferingOnlyInCase_AreTwoEntriesInOneLedger()
    {
        var seed = await SeedAsync();

        var outcome = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, Entry(seed, Guid.NewGuid(), "Inv-1"), Entry(seed, Guid.NewGuid(), "inv-1"));

        Assert.Null(outcome.Error);
    }

    [Fact]
    public async Task SameExternalIdInTwoTenants_IsAccepted()
    {
        var seed = await SeedAsync();
        var foreign = seed with { Tenant = seed.ForeignTenant, Ledger = seed.ForeignLedger };
        var first = Guid.NewGuid();
        Assert.Null((await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: true, Entry(seed, first, "same"), Line(seed, first, 0, seed.Account, 100, "USD", 1), Line(seed, first, 1, seed.OtherAccount, 100, "USD", 2))).Error);

        var outcome = await RunAsync(TestCluster.MigratorRole, seed.ForeignTenant, commit: false, Entry(foreign, Guid.NewGuid(), "same"));

        Assert.Null(outcome.Error);
    }

    [Fact]
    public async Task SameExternalIdInTwoLedgersOfOneTenant_IsAccepted()
    {
        var seed = await SeedAsync();

        var outcome = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, Entry(seed, Guid.NewGuid(), "same"), Entry(seed with { Ledger = seed.OtherLedger }, Guid.NewGuid(), "same"));

        Assert.Null(outcome.Error);
    }

    [Fact]
    public async Task LedgerKeysDifferingOnlyInCase_AreTwoLedgersOfOneTenant()
    {
        var seed = await SeedAsync();

        var outcome = await RunAsync(
            TestCluster.MigratorRole,
            seed.Tenant,
            commit: false,
            LedgerWithKeyBytes(seed.Tenant, Guid.NewGuid(), "Main"),
            LedgerWithKeyBytes(seed.Tenant, Guid.NewGuid(), "main"));

        Assert.Null(outcome.Error);
    }

    [Fact]
    public async Task SameLedgerKeyInOneTenant_IsRejectedAndInTwoTenantsIsAccepted()
    {
        var seed = await SeedAsync();

        var sameTenant = await RunAsync(
            TestCluster.MigratorRole,
            seed.Tenant,
            commit: false,
            LedgerWithKeyBytes(seed.Tenant, Guid.NewGuid(), "same"),
            LedgerWithKeyBytes(seed.Tenant, Guid.NewGuid(), "same"));
        var twoTenants = await RunAsync(
            TestCluster.MigratorRole,
            seed.ForeignTenant,
            commit: false,
            LedgerWithKeyBytes(seed.ForeignTenant, Guid.NewGuid(), "same"));

        AssertRejected(sameTenant, atStep: 1, UniqueViolation, "ux_ledgers_external_id");
        Assert.Null(twoTenants.Error);
    }

    [Fact]
    public async Task AccountKeysDifferingOnlyInCase_AreTwoAccountsInOneLedger()
    {
        var seed = await SeedAsync();

        var outcome = await RunAsync(
            TestCluster.MigratorRole,
            seed.Tenant,
            commit: false,
            AccountWithKeyBytes(seed, Guid.NewGuid(), "Cash"),
            AccountWithKeyBytes(seed, Guid.NewGuid(), "cash"));

        Assert.Null(outcome.Error);
    }

    [Fact]
    public async Task UnsetPostingDate_IsRejected()
    {
        var seed = await SeedAsync();
        var sql = $"INSERT INTO entries (tenant_id, ledger_id, id, external_id, posting_date, created_at, created_by) VALUES ('{seed.Tenant}', '{seed.Ledger}', '{Guid.NewGuid()}', 'a', '0001-01-01', now(), 'seed')";

        var outcome = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, sql);

        AssertRejected(outcome, atStep: 0, CheckViolation, "ck_entries_posting_date");
    }

    [Theory]
    [InlineData(-1, 100L, "USD", 1, "ck_lines_position")]
    [InlineData(0, 0L, "USD", 1, "ck_lines_amount")]
    [InlineData(0, -5L, "USD", 1, "ck_lines_amount")]
    [InlineData(0, 100L, "usd", 1, "ck_lines_currency")]
    [InlineData(0, 100L, "1USD", 1, "ck_lines_currency")]
    [InlineData(0, 100L, "USD", 0, "ck_lines_side")]
    [InlineData(0, 100L, "USD", 3, "ck_lines_side")]
    public async Task LineBreakingOneRule_IsRejectedByThatRule(int position, long amount, string currency, int side, string constraint)
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, Entry(seed, entry, "a"), Line(seed, entry, position, seed.Account, amount, currency, side));

        AssertRejected(outcome, atStep: 1, CheckViolation, constraint);
    }

    [Fact]
    public async Task LineAboveTheLargestAmount_IsRejectedByTheAmountRule()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, (BigInteger)Int128.MaxValue + 1, "USD", 1));

        AssertRejected(outcome, atStep: 1, CheckViolation, "ck_lines_amount");
    }

    [Fact]
    public async Task KeysOfTheFullLength_AreStoredInEveryTable_AndOneCharacterMore_IsRefused()
    {
        var seed = await SeedAsync();
        var longest = new string('k', ExternalId.MaxLength);

        var stored = await RunAsync(
            TestCluster.MigratorRole,
            seed.Tenant,
            commit: false,
            LedgerWithKeyBytes(seed.Tenant, Guid.NewGuid(), longest),
            AccountWithKeyBytes(seed, Guid.NewGuid(), longest),
            Entry(seed, Guid.NewGuid(), longest));
        var refused = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, Entry(seed, Guid.NewGuid(), longest + "k"));

        Assert.Null(stored.Error);
        AssertRejected(refused, atStep: 0, CheckViolation, "ck_entries_external_id");
    }

    [Fact]
    public async Task ExternalIdChecks_AcceptExactlyTheKeysThatTheTypeAccepts()
    {
        string[] listed =
        [
            "a", "INV-2026_12.19:7/b", "Aa0", "0x" + new string('f', 64), "pay:0x" + new string('f', 64) + ":3",
            "", new string('x', 64), new string('x', 65), new string('x', ExternalId.MaxLength), new string('x', ExternalId.MaxLength + 1),
            "a b", "a\n", "a\tb", "caf\u00e9", "a@b", "a\\b", "a+b=",
        ];
        var everyCharacterInEveryPlace = Enumerable.Range(1, 127).Select(code => (char)code)
            .Concat(['\u00E9', '\u0660', '\uFF41'])
            .SelectMany(character => new[] { $"{character}ab", $"a{character}b", $"ab{character}" });
        var keys = listed.Concat(everyCharacterInEveryPlace).Distinct().ToArray();
        var literals = string.Join(", ", keys.Select(key => $"'{key.Replace("'", "''", StringComparison.Ordinal)}'"));
        var expected = keys.Where(TypeAccepts).Order(StringComparer.Ordinal).ToList();

        foreach (var table in new[] { "entries", "accounts", "ledgers" })
        {
            var check = (await database.ColumnAsync(
                $"SELECT pg_get_expr(conbin, conrelid) FROM pg_constraint WHERE conname = 'ck_{table}_external_id' AND conrelid = '{table}'::regclass AND convalidated")).Single();

            var accepted = await database.ColumnAsync(
                $"SELECT external_id FROM unnest(ARRAY[{literals}]::text[]) AS probe(external_id) WHERE {check} ORDER BY external_id COLLATE \"C\"");

            Assert.Equal(expected, accepted);
        }

        static bool TypeAccepts(string key) => Record.Exception(() => new ExternalId(key)) is null;
    }

    [Fact]
    public async Task CreatedByChecks_AcceptExactlyTheNamesThatTheTypeAccepts()
    {
        string[] listed = ["billing", "!~", "", "a b", new string('x', CallerName.MaxLength), new string('x', CallerName.MaxLength + 1)];
        var everyCharacterInEveryPlace = Enumerable.Range(1, 127).Select(code => (char)code)
            .Concat(['\u00E9', '\u0660', '\uFF41'])
            .SelectMany(character => new[] { $"{character}ab", $"a{character}b", $"ab{character}" });
        var names = listed.Concat(everyCharacterInEveryPlace).Distinct().ToArray();
        var literals = string.Join(", ", names.Select(name => $"'{name.Replace("'", "''", StringComparison.Ordinal)}'"));
        var expected = names.Where(TypeAccepts).Order(StringComparer.Ordinal).ToList();
        await using var context = new LedgerDbContext(LedgerDbContext.CreateOptions("Host=unused"), tenant: null);
        var tables = context.Model.GetEntityTypes()
            .Where(entity => entity.FindProperty("CreatedBy") is not null)
            .Select(entity => entity.GetTableName())
            .ToList();

        Assert.NotEmpty(tables);
        foreach (var table in tables)
        {
            var check = (await database.ColumnAsync(
                $"SELECT pg_get_expr(conbin, conrelid) FROM pg_constraint WHERE conname = 'ck_{table}_created_by' AND conrelid = '{table}'::regclass AND convalidated")).Single();

            var accepted = await database.ColumnAsync(
                $"SELECT created_by FROM unnest(ARRAY[{literals}]::text[]) AS probe(created_by) WHERE {check} ORDER BY created_by COLLATE \"C\"");

            Assert.Equal(expected, accepted);
        }

        static bool TypeAccepts(string name) => Record.Exception(() => new CallerName(name)) is null;
    }

    [Fact]
    public async Task CurrencyCheck_AcceptsExactlyTheCodesThatTheTypeAccepts()
    {
        string[] listed =
        [
            "USD", "A", "TOKN", "TOKEN", "TOKN.NET1", "TOKN-NET2", "X_1", "A1", "A.B-C_1", "TOKN1.NET2-X", "ABCDEFGHIJKLMNOP",
            "", "ABCDEFGHIJKLMNOPQ", "usd", "Tokn", "1USD", ".USD", "USD.", "USD..X", "USD.-X", "USD_",
            "US D", " USD", "USD ", "USD\n", "U$D", "USD@X", "USD/X", "\u00DCSD", "\uFF35SD",
        ];
        var everyCharacterInEveryPlace = Enumerable.Range(1, 127)
            .Select(code => (char)code)
            .Concat(['\u00DC', '\u0660', '\uFF35'])
            .SelectMany(character => new[] { $"{character}AB", $"A{character}B", $"AB{character}" });
        var codes = listed.Concat(everyCharacterInEveryPlace).Distinct().ToArray();
        var check = (await database.ColumnAsync(
            "SELECT pg_get_expr(conbin, conrelid) FROM pg_constraint WHERE conname = 'ck_lines_currency'")).Single();
        var literals = string.Join(", ", codes.Select(code => $"'{code.Replace("'", "''", StringComparison.Ordinal)}'"));

        var accepted = await database.ColumnAsync(
            $"SELECT currency FROM unnest(ARRAY[{literals}]::text[]) AS probe(currency) WHERE {check} ORDER BY currency COLLATE \"C\"");

        Assert.Equal(codes.Where(code => CurrencyCode.TryParse(code, out _)).Order(StringComparer.Ordinal), accepted);
    }

    [Fact]
    public async Task BalanceRuleCheck_AcceptsExactlyTheValuesOfTheType()
    {
        var defined = Enum.GetValues<BalanceRule>().Select(rule => (short)rule).ToArray();
        var values = defined
            .Concat([short.MinValue, (short)-1, (short)0, (short)(defined.Max() + 1), short.MaxValue])
            .Distinct()
            .Order()
            .ToArray();
        var check = (await database.ColumnAsync(
            "SELECT pg_get_expr(conbin, conrelid) FROM pg_constraint WHERE conname = 'ck_accounts_balance_rule' AND conrelid = 'accounts'::regclass AND convalidated")).Single();
        var literals = string.Join(", ", values.Select(value => value.ToString(CultureInfo.InvariantCulture)));

        var accepted = await database.ColumnAsync(
            $"SELECT balance_rule::text FROM unnest(ARRAY[{literals}]::smallint[]) AS probe(balance_rule) WHERE {check} ORDER BY balance_rule");

        Assert.Equal(
            values.Where(value => Enum.IsDefined((BalanceRule)value)).Select(value => value.ToString(CultureInfo.InvariantCulture)),
            accepted);
    }

    [Fact]
    public async Task LineWithAnAccountOfAnotherLedger_IsRejected()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.AccountInOtherLedger, 100, "USD", 1));

        AssertRejected(outcome, atStep: 1, ForeignKeyViolation, "FK_lines_accounts_tenant_id_ledger_id_account_id");
    }

    [Fact]
    public async Task LineWithAnAccountOfAnotherTenant_IsRejected()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.ForeignAccount, 100, "USD", 1));

        AssertRejected(outcome, atStep: 1, ForeignKeyViolation, "FK_lines_accounts_tenant_id_ledger_id_account_id");
    }

    [Fact]
    public async Task EntryInALedgerOfAnotherTenant_IsRejected()
    {
        var seed = await SeedAsync();

        var outcome = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, Entry(seed with { Ledger = seed.ForeignLedger }, Guid.NewGuid(), "a"));

        AssertRejected(outcome, atStep: 0, ForeignKeyViolation, "FK_entries_ledgers_tenant_id_ledger_id");
    }

    [Fact]
    public async Task RowsOfAnotherTenant_AreInvisibleToTheServerRole()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        var foreignEntry = Guid.NewGuid();
        Assert.Null((await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2))).Error);
        var foreign = seed with { Tenant = seed.ForeignTenant, Ledger = seed.ForeignLedger };
        Assert.Null((await RunAsync(TestCluster.ServerRole, seed.ForeignTenant, commit: true, Entry(foreign, foreignEntry, "a"), Line(foreign, foreignEntry, 0, seed.ForeignAccount, 5, "USD", 1), Line(foreign, foreignEntry, 1, seed.ForeignAccount, 5, "USD", 2))).Error);

        var own = await VisibleRowsAsync(seed.Tenant);
        var other = await VisibleRowsAsync(seed.ForeignTenant);

        Assert.Equal(3, own);
        Assert.Equal(3, other);
    }

    [Fact]
    public async Task TwoLinesOfOneEntryAtTheSamePosition_AreRejected()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();

        var outcome = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 0, seed.OtherAccount, 100, "USD", 2));

        AssertRejected(outcome, atStep: 2, UniqueViolation, "PK_lines");
    }

    [Fact]
    public async Task EntryOfAnotherTenant_IsRejectedByThePolicyEvenWithItsOwnLedger()
    {
        var seed = await SeedAsync();

        var outcome = await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: false, Entry(seed with { Tenant = seed.ForeignTenant, Ledger = seed.ForeignLedger }, Guid.NewGuid(), "a"));

        Assert.NotNull(outcome.Error);
        Assert.Equal(0, outcome.Step);
        Assert.Equal("42501", outcome.Error.SqlState);
    }

    [Fact]
    public async Task ATemporaryEntriesTable_DoesNotStandInForTheEntryOfAStoredLine()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        Assert.Null((await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2))).Error);
        var shadow = Entry(seed, entry, "a", table: "pg_temp.entries");

        var outcome = await RunAsync(
            TestCluster.ServerRole,
            seed.Tenant,
            commit: true,
            "CREATE TEMP TABLE entries (LIKE public.entries INCLUDING DEFAULTS) ON COMMIT DROP",
            shadow,
            Line(seed, entry, 2, seed.Account, 5, "USD", 1));

        AssertRejected(outcome, atStep: 2, CheckViolation, "line_in_entry_transaction");
    }

    [Fact]
    public async Task TemporaryTablesNamedLikeJournalTables_DoNotStandInForThem()
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        var publicLine = (Func<int, Guid, long, int, string>)((position, account, amount, side) =>
            Line(seed, entry, position, account, amount, "USD", side, table: "public.lines"));

        var outcome = await RunAsync(
            TestCluster.ServerRole,
            seed.Tenant,
            commit: true,
            "CREATE TEMP TABLE lines (LIKE public.lines) ON COMMIT DROP",
            Line(seed, entry, 0, seed.Account, 100, "USD", 1, table: "pg_temp.lines", withDate: true),
            Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2, table: "pg_temp.lines", withDate: true),
            Entry(seed, entry, "a", table: "public.entries"),
            publicLine(0, seed.Account, 100, 1),
            publicLine(1, seed.OtherAccount, 90, 2));

        AssertRejected(outcome, atStep: 6, CheckViolation, "entry_balanced");
    }

    [Theory]
    [InlineData("UPDATE entries SET posting_date = '2026-12-20'")]
    [InlineData("UPDATE entries SET external_id = 'b'")]
    [InlineData("DELETE FROM entries")]
    [InlineData("UPDATE lines SET amount = 1")]
    [InlineData("DELETE FROM lines")]
    [InlineData("TRUNCATE lines")]
    public async Task StoredEntry_CannotBeChangedByTheRoleThatOwnsTheTables(string statement)
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        Assert.Null((await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2))).Error);

        var outcome = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, statement);

        AssertRejected(outcome, atStep: 0, CheckViolation, "journal_is_append_only");
        Assert.Null(outcome.Error!.Detail);
        Assert.DoesNotContain(entry.ToString(), outcome.Error.MessageText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(seed.Tenant.ToString(), outcome.Error.MessageText, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("entries", "lines", "TRUNCATE entries CASCADE")]
    [InlineData("lines", "entries", "TRUNCATE ledgers CASCADE")]
    public async Task TruncateThatReachesATableThroughACascade_IsRejectedByTheTriggerOfTheTableItReaches(string disabled, string rejecting, string statement)
    {
        var seed = await SeedAsync();
        var entry = Guid.NewGuid();
        Assert.Null((await RunAsync(TestCluster.ServerRole, seed.Tenant, commit: true, Entry(seed, entry, "a"), Line(seed, entry, 0, seed.Account, 100, "USD", 1), Line(seed, entry, 1, seed.OtherAccount, 100, "USD", 2))).Error);

        var outcome = await RunAsync(TestCluster.MigratorRole, seed.Tenant, commit: false, $"ALTER TABLE {disabled} DISABLE TRIGGER {disabled}_no_truncate", statement);

        AssertRejected(outcome, atStep: 1, CheckViolation, "journal_is_append_only");
        Assert.Contains($"TRUNCATE on {rejecting} ", outcome.Error!.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryKeyAndForeignKeyOfEveryTable_StartsWithTheTenant()
    {
        var offenders = await database.ColumnAsync("""
            WITH tables AS (
                SELECT oid FROM pg_class
                WHERE relnamespace = 'public'::regnamespace AND relkind = 'r' AND relname <> '__EFMigrationsHistory')
            SELECT c.conrelid::regclass || ' ' || c.conname
            FROM pg_constraint c
            WHERE c.conrelid IN (SELECT oid FROM tables)
              AND c.contype IN ('p', 'u', 'f')
              AND (SELECT a.attname FROM pg_attribute a WHERE a.attrelid = c.conrelid AND a.attnum = c.conkey[1]) IS DISTINCT FROM 'tenant_id'
            UNION ALL
            SELECT i.indrelid::regclass || ' ' || i.indexrelid::regclass
            FROM pg_index i
            WHERE i.indrelid IN (SELECT oid FROM tables)
              AND (SELECT a.attname FROM pg_attribute a WHERE a.attrelid = i.indrelid AND a.attnum = i.indkey[0]) IS DISTINCT FROM 'tenant_id'
            """);

        Assert.Empty(offenders);
    }

    private async Task<long> VisibleRowsAsync(Guid tenant)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var connection = await database.OpenAsync(TestCluster.ServerRole);
        await using var transaction = await connection.BeginTransactionAsync(cancel);
        await using var setting = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection, transaction);
        setting.Parameters.AddWithValue("tenant", tenant.ToString());
        await setting.ExecuteNonQueryAsync(cancel);
        await using var count = new NpgsqlCommand("SELECT (SELECT count(*) FROM entries) + (SELECT count(*) FROM lines)", connection, transaction);
        return (long)(await count.ExecuteScalarAsync(cancel))!;
    }

    private static string Entry(Seed seed, Guid id, string externalId, string table = "entries") =>
        $"INSERT INTO {table} (tenant_id, ledger_id, id, external_id, posting_date, created_at, created_by) VALUES ('{seed.Tenant}', '{seed.Ledger}', '{id}', '{externalId}', '2026-12-19', now(), 'seed')";

    private static string EntryStampedAs(Seed seed, Guid id, string externalId, string transactionIdSql) =>
        $"INSERT INTO entries (tenant_id, ledger_id, id, external_id, posting_date, created_at, transaction_id, created_by) VALUES ('{seed.Tenant}', '{seed.Ledger}', '{id}', '{externalId}', '2026-12-19', now(), {transactionIdSql}, 'seed')";

    private static string AccountWithKeyBytes(Seed seed, Guid id, string key) =>
        $"INSERT INTO accounts (tenant_id, ledger_id, id, external_id, balance_rule, created_at, created_by) VALUES ('{seed.Tenant}', '{seed.Ledger}', '{id}', convert_from('\\x{Convert.ToHexString(Encoding.UTF8.GetBytes(key))}'::bytea, 'UTF8'), 1, now(), 'seed')";

    private static string LedgerWithKeyBytes(Guid tenant, Guid id, string key) =>
        $"INSERT INTO ledgers (tenant_id, id, external_id, created_at, created_by) VALUES ('{tenant}', '{id}', convert_from('\\x{Convert.ToHexString(Encoding.UTF8.GetBytes(key))}'::bytea, 'UTF8'), now(), 'seed')";

    private static string Line(Seed seed, Guid entry, int position, Guid account, BigInteger amount, string currency, int side, string table = "lines", bool withDate = false) =>
        $"INSERT INTO {table} (tenant_id, ledger_id, entry_id, position, account_id, amount, currency, side{(withDate ? ", posting_date" : "")}) VALUES ('{seed.Tenant}', '{seed.Ledger}', '{entry}', {position}, '{account}', {amount}, '{currency}', {side}{(withDate ? ", '2026-12-19'" : "")})";

    private static void AssertRejected(Outcome outcome, int atStep, string sqlState, string constraint)
    {
        Assert.NotNull(outcome.Error);
        Assert.Equal(atStep, outcome.Step);
        Assert.Equal(sqlState, outcome.Error.SqlState);
        Assert.Equal(constraint, outcome.Error.ConstraintName);
    }

    private async Task<Outcome> RunAsync(string role, Guid tenant, bool commit, params string[] statements)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var connection = await database.OpenAsync(role);
        await using var transaction = await connection.BeginTransactionAsync(cancel);
        await using (var setting = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant, true)", connection, transaction))
        {
            setting.Parameters.AddWithValue("tenant", tenant.ToString());
            await setting.ExecuteNonQueryAsync(cancel);
        }

        for (var step = 0; step < statements.Length; step++)
        {
            try
            {
                await using var command = new NpgsqlCommand(statements[step], connection, transaction);
                await command.ExecuteNonQueryAsync(cancel);
            }
            catch (PostgresException error)
            {
                return new Outcome(error, step);
            }
        }

        if (!commit)
        {
            await transaction.RollbackAsync(cancel);
            return new Outcome(null, statements.Length);
        }

        try
        {
            await transaction.CommitAsync(cancel);
        }
        catch (PostgresException error)
        {
            return new Outcome(error, statements.Length);
        }

        return new Outcome(null, statements.Length);
    }

    private async Task<Seed> SeedAsync()
    {
        var seed = new Seed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using var connection = await database.OpenAsync();
        await using var command = new NpgsqlCommand($"""
            INSERT INTO ledgers (tenant_id, id, external_id, created_at, created_by) VALUES
                ('{seed.Tenant}', '{seed.Ledger}', 'ledger', now(), 'seed'),
                ('{seed.Tenant}', '{seed.OtherLedger}', 'other-ledger', now(), 'seed'),
                ('{seed.ForeignTenant}', '{seed.ForeignLedger}', 'foreign-ledger', now(), 'seed');
            INSERT INTO accounts (tenant_id, ledger_id, id, external_id, balance_rule, created_at, created_by) VALUES
                ('{seed.Tenant}', '{seed.Ledger}', '{seed.Account}', 'account', 1, now(), 'seed'),
                ('{seed.Tenant}', '{seed.Ledger}', '{seed.OtherAccount}', 'other-account', 1, now(), 'seed'),
                ('{seed.Tenant}', '{seed.OtherLedger}', '{seed.AccountInOtherLedger}', 'account-in-other-ledger', 1, now(), 'seed'),
                ('{seed.ForeignTenant}', '{seed.ForeignLedger}', '{seed.ForeignAccount}', 'foreign-account', 1, now(), 'seed');
            """, connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return seed;
    }

    private sealed record Outcome(PostgresException? Error, int Step);

    private sealed record Seed(
        Guid Tenant,
        Guid Ledger,
        Guid OtherLedger,
        Guid Account,
        Guid OtherAccount,
        Guid AccountInOtherLedger,
        Guid ForeignTenant,
        Guid ForeignLedger,
        Guid ForeignAccount);
}
