using System.Globalization;
using Magntre.Sdk.Tokens;
using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.AspNetCore;

internal static partial class RegistrationLog
{
    public static void Write(ILogger logger, string target, RegistrationEvent happened)
    {
        switch (happened)
        {
            case Registered:
                Accepted(logger, target);
                break;
            case RegistrationFailed failed:
                Failed(
                    logger,
                    target,
                    failed.Status ?? "none",
                    failed.Detail,
                    failed.LastSuccess?.UtcDateTime.ToString("u", CultureInfo.InvariantCulture) ?? "not since the server started");
                break;
            case IgnoredScopesChanged { Scopes: [] }:
                NoneIgnored(logger, target);
                break;
            case IgnoredScopesChanged ignored:
                Ignored(logger, target, string.Join(", ", ignored.Scopes));
                break;
        }
    }

    [LoggerMessage(
        EventId = 6,
        Level = LogLevel.Information,
        Message = "The platform core accepted the registration of target {Target}.")]
    private static partial void Accepted(ILogger logger, string target);

    [LoggerMessage(
        EventId = 7,
        Level = LogLevel.Warning,
        Message = "The registration of target {Target} with the platform core failed with status {Status}. "
            + "Last accepted: {LastAccepted}. Cause: {Cause}")]
    private static partial void Failed(ILogger logger, string target, string status, string cause, string lastAccepted);

    [LoggerMessage(
        EventId = 8,
        Level = LogLevel.Warning,
        Message = "The platform core ignores these scopes of target {Target}, which its configuration does not list: {Scopes}.")]
    private static partial void Ignored(ILogger logger, string target, string scopes);

    [LoggerMessage(
        EventId = 9,
        Level = LogLevel.Information,
        Message = "The platform core ignores no scope of target {Target} any more.")]
    private static partial void NoneIgnored(ILogger logger, string target);
}
