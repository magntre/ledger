using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

internal static partial class EntryStoreLog
{
    [LoggerMessage(EventId = 21, Level = LogLevel.Information, Message = "Append in tenant {Tenant}, ledger {Ledger} repeated entry {Entry}")]
    public static partial void Replayed(ILogger logger, Guid tenant, Guid ledger, Guid entry);

    [LoggerMessage(EventId = 22, Level = LogLevel.Warning, Message = "Append in tenant {Tenant}, ledger {Ledger} conflicts with entry {Entry}")]
    public static partial void Conflicted(ILogger logger, Guid tenant, Guid ledger, Guid entry);

    [LoggerMessage(EventId = 23, Level = LogLevel.Information, Message = "Append in tenant {Tenant}, ledger {Ledger} met a concurrent append of the same external ID or reversal of the same entry and reads again")]
    public static partial void RetriedAfterRace(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 24, Level = LogLevel.Warning, Message = "Append in tenant {Tenant}, ledger {Ledger} gave up waiting for a lock after {LockTimeoutMilliseconds} ms")]
    public static partial void Busy(ILogger logger, Guid tenant, Guid ledger, long lockTimeoutMilliseconds);

    [LoggerMessage(EventId = 25, Level = LogLevel.Warning, Message = "Append in tenant {Tenant}, ledger {Ledger} was refused because its posting date is in a locked period")]
    public static partial void PeriodLocked(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 26, Level = LogLevel.Warning, Message = "Append in tenant {Tenant}, ledger {Ledger} was refused because it takes an account with a balance rule below zero")]
    public static partial void Overdrawn(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 27, Level = LogLevel.Warning, Message = "Append in tenant {Tenant} named ledger {Ledger}, which does not exist")]
    public static partial void NoSuchLedger(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 28, Level = LogLevel.Warning, Message = "Append in tenant {Tenant}, ledger {Ledger} named an account that the ledger does not have")]
    public static partial void NoSuchAccount(ILogger logger, Guid tenant, Guid ledger);

    [LoggerMessage(EventId = 29, Level = LogLevel.Warning, Message = "Append in tenant {Tenant}, ledger {Ledger} was refused as a reversal")]
    public static partial void ReversalRefused(ILogger logger, Guid tenant, Guid ledger);
}
