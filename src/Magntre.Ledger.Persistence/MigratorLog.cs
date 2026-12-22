using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

internal static partial class MigratorLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Migrating database {Database} as role {Role}, lock timeout {LockTimeoutSeconds} s, statement timeout {StatementTimeoutSeconds} s")]
    public static partial void Starting(ILogger logger, string database, string role, int lockTimeoutSeconds, int statementTimeoutSeconds);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Applying migration {Migration}")]
    public static partial void Applying(ILogger logger, string migration);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "Applied migration {Migration} in {ElapsedMilliseconds} ms")]
    public static partial void Applied(ILogger logger, string migration, long elapsedMilliseconds);

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "Finished: {Count} migration(s) applied")]
    public static partial void Finished(ILogger logger, int count);

    [LoggerMessage(EventId = 5, Level = LogLevel.Warning, Message = "This server does not support client_connection_check_interval: if this run is killed during a statement, its session may keep the advisory lock until the statement ends")]
    public static partial void ClientCheckUnsupported(ILogger logger);
}
