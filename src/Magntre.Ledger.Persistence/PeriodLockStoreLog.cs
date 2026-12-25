using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

internal static partial class PeriodLockStoreLog
{
    [LoggerMessage(EventId = 51, Level = LogLevel.Information, Message = "Ledger {Ledger} in tenant {Tenant} was locked through {Through:O}")]
    public static partial void Locked(ILogger logger, Guid tenant, Guid ledger, DateOnly through);

    [LoggerMessage(EventId = 52, Level = LogLevel.Information, Message = "Lock of ledger {Ledger} in tenant {Tenant} was already covered by an earlier lock")]
    public static partial void AlreadyLocked(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 53, Level = LogLevel.Warning, Message = "Lock of ledger {Ledger} in tenant {Tenant} gave up waiting for a lock after {LockTimeoutMilliseconds} ms")]
    public static partial void Busy(ILogger logger, Guid tenant, Guid ledger, long lockTimeoutMilliseconds);

    [LoggerMessage(EventId = 54, Level = LogLevel.Information, Message = "Lock of ledger {Ledger} in tenant {Tenant} found no such ledger")]
    public static partial void NoSuchLedger(ILogger logger, Guid tenant, Guid ledger);
}
