using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

internal static partial class AccountListStoreLog
{
    [LoggerMessage(EventId = 72, Level = LogLevel.Information, Message = "Accounts of ledger {Ledger} in tenant {Tenant} found no such ledger")]
    public static partial void NoSuchLedger(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 73, Level = LogLevel.Warning, Message = "Accounts of ledger {Ledger} in tenant {Tenant} gave up, waiting for a lock for more than {LockTimeoutMilliseconds} ms")]
    public static partial void Busy(ILogger logger, Guid tenant, Guid ledger, long lockTimeoutMilliseconds);
}
