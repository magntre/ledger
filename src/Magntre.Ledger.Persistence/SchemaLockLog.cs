using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Persistence;

internal static partial class SchemaLockLog
{
    [LoggerMessage(EventId = 11, Level = LogLevel.Information, Message = "Checking database {Database} as role {Role}")]
    public static partial void Checking(ILogger logger, string database, string role);

    [LoggerMessage(EventId = 12, Level = LogLevel.Information, Message = "Now {Step}")]
    public static partial void Step(ILogger logger, string step);

    [LoggerMessage(EventId = 13, Level = LogLevel.Information, Message = "The database fits this build and the role is as required")]
    public static partial void Passed(ILogger logger);
}
