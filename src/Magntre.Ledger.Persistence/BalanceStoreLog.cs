using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

internal static partial class BalanceStoreLog
{
    [LoggerMessage(EventId = 61, Level = LogLevel.Information, Message = "Balance of an account of ledger {Ledger} in tenant {Tenant} found no such account")]
    public static partial void NoSuchAccount(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 62, Level = LogLevel.Warning, Message = "Balance of an account of ledger {Ledger} in tenant {Tenant} has a total that does not fit in 128 bits")]
    public static partial void TotalTooLarge(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 63, Level = LogLevel.Warning, Message = "Balance of an account of ledger {Ledger} in tenant {Tenant} gave up, waiting for a lock for more than {LockTimeoutMilliseconds} ms")]
    public static partial void Busy(ILogger logger, Guid tenant, Guid ledger, long lockTimeoutMilliseconds);

    [LoggerMessage(EventId = 64, Level = LogLevel.Information, Message = "Balance of an account of ledger {Ledger} in tenant {Tenant} found no such ledger")]
    public static partial void NoSuchLedger(ILogger logger, Guid tenant, Guid ledger);
}
