namespace Magntre.Ledger.Persistence.Tests;

public sealed class SchemaLockJudgementTests
{
    private static readonly string[] Compiled = ["001_a", "002_b"];

    private static TableFacts Table(
        bool enabled = true,
        bool forced = true,
        bool tenantColumn = true,
        long policies = 1,
        long tenantPolicies = 1) =>
        new("ledgers", enabled, forced, tenantColumn, policies, tenantPolicies);

    [Fact]
    public void A_database_level_with_the_build_is_accepted() =>
        Assert.Null(SchemaLockJudgement.History(Compiled, Compiled));

    [Fact]
    public void A_database_with_no_history_is_behind()
    {
        var text = SchemaLockJudgement.History([], Compiled);

        Assert.Contains("behind", text, StringComparison.Ordinal);
        Assert.Contains("run migrate", text, StringComparison.Ordinal);
        Assert.Contains("001_a, 002_b", text, StringComparison.Ordinal);
        Assert.Contains("applied no migrations", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_database_behind_names_both_sets()
    {
        var text = SchemaLockJudgement.History(["001_a"], Compiled);

        Assert.Contains("it lacks 002_b, so run migrate", text, StringComparison.Ordinal);
        Assert.Contains("This build contains 2 (001_a, 002_b)", text, StringComparison.Ordinal);
        Assert.Contains("applied 1 (001_a)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_database_ahead_is_refused_and_does_not_say_to_run_migrate()
    {
        var text = SchemaLockJudgement.History(["001_a", "002_b", "003_c"], Compiled);

        Assert.Contains("ahead of this build", text, StringComparison.Ordinal);
        Assert.Contains("003_c", text, StringComparison.Ordinal);
        Assert.DoesNotContain("run migrate", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_database_that_is_behind_and_ahead_says_both()
    {
        var text = SchemaLockJudgement.History(["001_a", "009_z"], Compiled);

        Assert.Contains("ahead", text, StringComparison.Ordinal);
        Assert.Contains("behind", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_correct_table_is_accepted() =>
        Assert.Empty(SchemaLockJudgement.Catalog([Table()], [new FunctionFacts(false)]));

    [Fact]
    public void Row_level_security_that_is_off_is_refused() =>
        Assert.Equal(["row-level security is off on table ledgers"], SchemaLockJudgement.Catalog([Table(enabled: false)], [new FunctionFacts(false)]));

    [Fact]
    public void Row_level_security_that_is_not_forced_is_refused() =>
        Assert.Single(SchemaLockJudgement.Catalog([Table(forced: false)], [new FunctionFacts(false)]));

    [Fact]
    public void A_table_without_a_tenant_column_is_refused() =>
        Assert.Single(SchemaLockJudgement.Catalog([Table(tenantColumn: false)], [new FunctionFacts(false)]));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 1)]
    [InlineData(1, 0)]
    public void A_table_without_exactly_the_tenant_policy_is_refused(long policies, long tenantPolicies) =>
        Assert.Single(SchemaLockJudgement.Catalog([Table(policies: policies, tenantPolicies: tenantPolicies)], [new FunctionFacts(false)]));

    [Fact]
    public void A_missing_tenant_function_is_refused() =>
        Assert.Equal(["function current_tenant_id() is missing"], SchemaLockJudgement.Catalog([Table()], []));

    [Fact]
    public void A_security_definer_tenant_function_is_refused() =>
        Assert.Equal(["function current_tenant_id() is SECURITY DEFINER"], SchemaLockJudgement.Catalog([Table()], [new FunctionFacts(true)]));

    [Fact]
    public void A_database_with_no_tables_needs_no_function() =>
        Assert.Empty(SchemaLockJudgement.Catalog([], []));

    [Fact]
    public void Every_table_is_reported() =>
        Assert.Equal(2, SchemaLockJudgement.Catalog([Table(enabled: false), Table(forced: false)], [new FunctionFacts(false)]).Count);
}
