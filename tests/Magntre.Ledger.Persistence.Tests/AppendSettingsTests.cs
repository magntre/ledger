namespace Magntre.Ledger.Persistence.Tests;

public class AppendSettingsTests
{
    private static readonly TimeSpan Ms = TimeSpan.FromMilliseconds(1);

    [Fact]
    public void Defaults_KeepTheLockTimeoutBelowTheStatementTimeout()
    {
        var settings = new AppendSettings();

        Assert.True(settings.LockTimeout < settings.StatementTimeout);
        Assert.Equal(settings.StatementTimeout + TimeSpan.FromSeconds(10), settings.ClientCommandTimeout);
    }

    [Fact]
    public void Bounds_AreAcceptedAtBothEnds()
    {
        _ = new AppendSettings(Ms, TimeSpan.FromMilliseconds(2), Ms);
        _ = new AppendSettings(AppendSettings.MaxLockTimeout, AppendSettings.MaxStatementTimeout, AppendSettings.MaxIdleInTransactionTimeout);
    }

    [Theory]
    [InlineData(0, 10, 10)]
    [InlineData(1, 0, 10)]
    [InlineData(1, 10, 0)]
    [InlineData(-1, 10, 10)]
    [InlineData(61_000, 120_000, 10)]
    [InlineData(1_000, 600_001, 10)]
    [InlineData(1_000, 5_000, 600_001)]
    [InlineData(5_000, 5_000, 10)]
    [InlineData(6_000, 5_000, 10)]
    public void OutOfRange_IsRefused(int lockMilliseconds, int statementMilliseconds, int idleMilliseconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AppendSettings(
            TimeSpan.FromMilliseconds(lockMilliseconds),
            TimeSpan.FromMilliseconds(statementMilliseconds),
            TimeSpan.FromMilliseconds(idleMilliseconds)));
    }

    [Fact]
    public void LargestSettings_KeepTheClientTimeoutAboveTheStatementTimeoutAndWithinAnInt()
    {
        var largest = new AppendSettings(
            AppendSettings.MaxLockTimeout,
            AppendSettings.MaxStatementTimeout,
            AppendSettings.MaxIdleInTransactionTimeout);

        Assert.True(largest.ClientCommandTimeout > largest.StatementTimeout);
        Assert.True(largest.ClientCommandTimeout.TotalSeconds < int.MaxValue);
    }

    [Fact]
    public void LockAndStatementTimeouts_ThatTruncateToTheSameMillisecond_AreRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AppendSettings(
            TimeSpan.FromMilliseconds(1.5),
            TimeSpan.FromMilliseconds(1.9),
            TimeSpan.FromSeconds(1)));
        _ = new AppendSettings(TimeSpan.FromMilliseconds(1.5), TimeSpan.FromMilliseconds(2.1), TimeSpan.FromSeconds(1));
    }
}
