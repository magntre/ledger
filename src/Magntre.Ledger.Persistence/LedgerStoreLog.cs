using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

internal static partial class LedgerStoreLog
{
    [LoggerMessage(EventId = 41, Level = LogLevel.Information, Message = "Create ledger in tenant {Tenant} repeated ledger {Ledger}")]
    public static partial void Replayed(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 42, Level = LogLevel.Information, Message = "Create ledger in tenant {Tenant} met a concurrent create of the same key and reads again")]
    public static partial void RetriedAfterRace(ILogger logger, Guid tenant);

    [LoggerMessage(EventId = 43, Level = LogLevel.Warning, Message = "Create ledger in tenant {Tenant} gave up waiting for a lock after {LockTimeoutMilliseconds} ms")]
    public static partial void Busy(ILogger logger, Guid tenant, long lockTimeoutMilliseconds);
}
