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

    [LoggerMessage(EventId = 65, Level = LogLevel.Information, Message = "Trial balance of ledger {Ledger} in tenant {Tenant} found no such ledger")]
    public static partial void TrialNoSuchLedger(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 66, Level = LogLevel.Warning, Message = "Trial balance of ledger {Ledger} in tenant {Tenant} has more than {MaxRows} rows")]
    public static partial void TrialTooManyRows(ILogger logger, Guid tenant, Guid ledger, long maxRows);

    [LoggerMessage(EventId = 67, Level = LogLevel.Warning, Message = "Trial balance of ledger {Ledger} in tenant {Tenant} has a total that does not fit in 128 bits")]
    public static partial void TrialTotalTooLarge(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 68, Level = LogLevel.Warning, Message = "Trial balance of ledger {Ledger} in tenant {Tenant} gave up, waiting for a lock for more than {LockTimeoutMilliseconds} ms")]
    public static partial void TrialBusy(ILogger logger, Guid tenant, Guid ledger, long lockTimeoutMilliseconds);
}
