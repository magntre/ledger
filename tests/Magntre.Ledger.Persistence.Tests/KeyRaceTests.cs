using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public class KeyRaceTests
{
    private const string Index = AppendFailure.LedgerKeyIndex;

    [Fact]
    public async Task Work_ThatSucceeds_RunsOnceAndReportsNoRace()
    {
        var calls = 0;
        var races = 0;

        var result = await KeyRace.RetryOnceAsync(() => Task.FromResult(++calls), Index, () => races++);

        Assert.Equal(1, result);
        Assert.Equal(0, races);
    }

    [Fact]
    public async Task ACollisionOnTheNamedIndex_RunsTheWorkOnceMoreAndReportsTheRaceOnce()
    {
        var calls = 0;
        var races = 0;

        var result = await KeyRace.RetryOnceAsync(
            () => ++calls == 1 ? throw Collision(Index) : Task.FromResult(calls),
            Index,
            () => races++);

        Assert.Equal(2, result);
        Assert.Equal(1, races);
    }

    [Fact]
    public async Task ASecondCollision_IsNotRetriedAndPropagates()
    {
        var calls = 0;
        var races = 0;

        await Assert.ThrowsAsync<PostgresException>(() => KeyRace.RetryOnceAsync<int>(
            () => throw Collision(Index, ++calls),
            Index,
            () => races++));

        Assert.Equal(2, calls);
        Assert.Equal(1, races);
    }

    [Theory]
    [InlineData("23505", "ux_accounts_external_id")]
    [InlineData("23505", "pk_ledgers")]
    [InlineData("23503", Index)]
    [InlineData("55P03", null)]
    public async Task AnyOtherFailure_IsNotRetried(string state, string? constraint)
    {
        var calls = 0;

        await Assert.ThrowsAsync<PostgresException>(() => KeyRace.RetryOnceAsync<int>(
            () => throw Failure(state, constraint, ++calls),
            Index,
            () => Assert.Fail("not a race")));

        Assert.Equal(1, calls);
    }

    private static PostgresException Collision(string index, int call = 0) => Failure("23505", index, call);

    private static PostgresException Failure(string state, string? constraint, int call) =>
        new($"text {call}", "ERROR", "ERROR", state, constraintName: constraint);
}
