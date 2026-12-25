using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.AspNetCore;

internal static partial class TokenLog
{
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "Refused a call to {Method}: {Reason}. Lines left out before this one: {LeftOut}")]
    public static partial void Refused(ILogger logger, string reason, string method, long leftOut);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "Refused a call to {Method}: {Reason}, sub {Subject}, jti {TokenId}. "
            + "Lines left out before this one: {LeftOut}")]
    public static partial void RefusedSigned(
        ILogger logger, string reason, string method, string? subject, string? tokenId, long leftOut);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Warning,
        Message = "Refused a call to {Method}: {Reason}, sub {Subject}, jti {TokenId}, iat {IssuedAt}, "
            + "exp {Expires}. Lines left out before this one: {LeftOut}")]
    public static partial void RefusedForTime(
        ILogger logger,
        string reason,
        string method,
        string? subject,
        string? tokenId,
        long issuedAt,
        long expires,
        long leftOut);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Error,
        Message = "A request arrived on a listener without UsePlatformTls and was not served. "
            + "Lines left out before this one: {LeftOut}")]
    public static partial void NotPlatformTls(ILogger logger, long leftOut);

    [LoggerMessage(
        EventId = 12,
        Level = LogLevel.Warning,
        Message = "Refused a call to {Method}: {Reason}, sub {Subject}, jti {TokenId}, dimensions {Dimensions}. "
            + "Lines left out before this one: {LeftOut}")]
    public static partial void RefusedForRestriction(
        ILogger logger,
        string reason,
        string method,
        string? subject,
        string? tokenId,
        string dimensions,
        long leftOut);

    [LoggerMessage(EventId = 5, Level = LogLevel.Warning, Message = "The key set fetch failed: {Cause}")]
    public static partial void KeyFetchFailed(ILogger logger, string cause);

    [LoggerMessage(
        EventId = 10,
        Level = LogLevel.Information,
        Message = "Ready: a usable key set of the platform core is held.")]
    public static partial void Ready(ILogger logger);

    [LoggerMessage(
        EventId = 11,
        Level = LogLevel.Warning,
        Message = "Not ready: no usable key set of the platform core is held, so every call is refused "
            + "as KEY_SET_UNAVAILABLE.")]
    public static partial void NotReady(ILogger logger);
}
