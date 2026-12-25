using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

internal static partial class EntryReadStoreLog
{
    [LoggerMessage(EventId = 74, Level = LogLevel.Information, Message = "Read of an entry of ledger {Ledger} in tenant {Tenant} found no such ledger")]
    public static partial void NoSuchLedger(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 75, Level = LogLevel.Information, Message = "Read of an entry of ledger {Ledger} in tenant {Tenant} found no such entry")]
    public static partial void NoSuchEntry(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 76, Level = LogLevel.Warning, Message = "Read of an entry of ledger {Ledger} in tenant {Tenant} gave up, waiting for a lock for more than {LockTimeoutMilliseconds} ms")]
    public static partial void Busy(ILogger logger, Guid tenant, Guid ledger, long lockTimeoutMilliseconds);
}
