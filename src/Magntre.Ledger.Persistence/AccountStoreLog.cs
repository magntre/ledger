using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

internal static partial class AccountStoreLog
{
    [LoggerMessage(EventId = 31, Level = LogLevel.Information, Message = "Create account in tenant {Tenant}, ledger {Ledger} repeated account {Account}")]
    public static partial void Replayed(ILogger logger, Guid tenant, Guid ledger, Guid account);

    [LoggerMessage(EventId = 32, Level = LogLevel.Information, Message = "Create account in tenant {Tenant}, ledger {Ledger} met a concurrent create of the same key and reads again")]
    public static partial void RetriedAfterRace(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 33, Level = LogLevel.Warning, Message = "Create account in tenant {Tenant}, ledger {Ledger} gave up waiting for a lock after {LockTimeoutMilliseconds} ms")]
    public static partial void Busy(ILogger logger, Guid tenant, Guid ledger, long lockTimeoutMilliseconds);

    [LoggerMessage(EventId = 34, Level = LogLevel.Warning, Message = "Create account in tenant {Tenant} named ledger {Ledger}, which does not exist")]
    public static partial void NoSuchLedger(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 35, Level = LogLevel.Warning, Message = "Create account in tenant {Tenant}, ledger {Ledger} conflicts with account {Account}, which has another balance rule")]
    public static partial void Conflict(ILogger logger, Guid tenant, Guid ledger, Guid account);
}
