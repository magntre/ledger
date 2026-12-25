using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

internal static partial class LineStoreLog
{
    [LoggerMessage(EventId = 69, Level = LogLevel.Information, Message = "Lines of an account of ledger {Ledger} in tenant {Tenant} found no such ledger")]
    public static partial void NoSuchLedger(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 70, Level = LogLevel.Information, Message = "Lines of an account of ledger {Ledger} in tenant {Tenant} found no such account")]
    public static partial void NoSuchAccount(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 71, Level = LogLevel.Warning, Message = "Lines of an account of ledger {Ledger} in tenant {Tenant} gave up, waiting for a lock for more than {LockTimeoutMilliseconds} ms")]
    public static partial void Busy(ILogger logger, Guid tenant, Guid ledger, long lockTimeoutMilliseconds);
}
