namespace Magntre.Ledger.Persistence.Tests;

public sealed class MigrationHistoryTests
{
    private static readonly string[] Compiled = ["001_a", "002_b", "003_c"];

    [Fact]
    public void A_fresh_database_is_accepted() =>
        Assert.Null(MigrationHistory.Refusal([], Compiled));

    [Fact]
    public void A_database_behind_in_order_is_accepted() =>
        Assert.Null(MigrationHistory.Refusal(["001_a"], Compiled));

    [Fact]
    public void A_database_level_with_the_build_is_accepted() =>
        Assert.Null(MigrationHistory.Refusal(Compiled, Compiled));

    [Fact]
    public void A_migration_this_build_does_not_contain_is_refused_and_named()
    {
        var refusal = MigrationHistory.Refusal(["001_a", "004_d"], Compiled);

        Assert.Contains("004_d", refusal, StringComparison.Ordinal);
        Assert.Contains("does not contain", refusal, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pending_migration_that_sorts_before_an_applied_one_is_refused_and_named()
    {
        var refusal = MigrationHistory.Refusal(["001_a", "003_c"], Compiled);

        Assert.Contains("002_b", refusal, StringComparison.Ordinal);
        Assert.Contains("out of order", refusal, StringComparison.Ordinal);
    }

    [Fact]
    public void Ids_are_compared_by_ordinal_value()
    {
        string[] compiled = ["20260101000000_b", "20260101000000_B"];

        Assert.Null(MigrationHistory.Refusal(["20260101000000_B"], compiled));
        Assert.NotNull(MigrationHistory.Refusal(["20260101000000_b"], compiled));
    }

    [Fact]
    public void Compare_names_what_the_database_lacks_and_what_it_has_extra()
    {
        var history = MigrationHistory.Compare(["001_a", "004_d"], Compiled);

        Assert.Equal(["004_d"], history.Unknown);
        Assert.Equal(["002_b", "003_c"], history.Missing);
        Assert.Equal(["002_b", "003_c"], history.OutOfOrder);
        Assert.Equal("004_d", history.Latest);
    }

    [Fact]
    public void Compare_of_a_fresh_database_has_nothing_unknown_and_nothing_out_of_order()
    {
        var history = MigrationHistory.Compare([], Compiled);

        Assert.Empty(history.Unknown);
        Assert.Equal(Compiled, history.Missing);
        Assert.Empty(history.OutOfOrder);
        Assert.Null(history.Latest);
    }
}
