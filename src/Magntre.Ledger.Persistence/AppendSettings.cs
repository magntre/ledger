namespace Magntre.Ledger.Persistence;

public sealed record AppendSettings
{
    public static readonly TimeSpan MaxLockTimeout = TimeSpan.FromSeconds(60);

    public static readonly TimeSpan MaxStatementTimeout = TimeSpan.FromMinutes(10);

    public static readonly TimeSpan MaxIdleInTransactionTimeout = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan ClientGrace = TimeSpan.FromSeconds(10);

    public AppendSettings()
        : this(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30))
    {
    }

    public AppendSettings(TimeSpan lockTimeout, TimeSpan statementTimeout, TimeSpan idleInTransactionTimeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lockTimeout, TimeSpan.FromMilliseconds(1));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(lockTimeout, MaxLockTimeout);
        ArgumentOutOfRangeException.ThrowIfLessThan(statementTimeout, TimeSpan.FromMilliseconds(1));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(statementTimeout, MaxStatementTimeout);
        ArgumentOutOfRangeException.ThrowIfLessThan(idleInTransactionTimeout, TimeSpan.FromMilliseconds(1));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(idleInTransactionTimeout, MaxIdleInTransactionTimeout);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(WholeMilliseconds(lockTimeout), WholeMilliseconds(statementTimeout), nameof(lockTimeout));

        LockTimeout = lockTimeout;
        StatementTimeout = statementTimeout;
        IdleInTransactionTimeout = idleInTransactionTimeout;
    }

    public TimeSpan LockTimeout { get; }

    public TimeSpan StatementTimeout { get; }

    public TimeSpan IdleInTransactionTimeout { get; }

    internal static long WholeMilliseconds(TimeSpan span) => (long)span.TotalMilliseconds;

    internal TimeSpan ClientCommandTimeout => StatementTimeout + ClientGrace;
}
