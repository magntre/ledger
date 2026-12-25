using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server;

internal static partial class ServeLog
{
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Listening on {Address}. Core {Core}, expected issuer {Issuer}, target name {TargetName}. "
            + "The server certificate ends {CertificateEnds:u}.")]
    public static partial void Listening(
        ILogger logger, string address, string core, string issuer, string targetName, DateTime certificateEnds);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "A certificate from {Variable} has ended or ends within {Days} days, on {Ends:u}: {Subject}. "
            + "Replace it and restart the server.")]
    public static partial void CertificateEnding(
        ILogger logger, string variable, int days, DateTime ends, string subject);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Warning,
        Message = "{Method} for tenant {Tenant} answered UNAVAILABLE. Failure: {Failure}. Trace {TraceId}.")]
    public static partial void Unavailable(
        ILogger logger, string method, string tenant, string failure, string? traceId);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Error,
        Message = "{Method} for tenant {Tenant} answered INTERNAL. Failure: {Failure}. Trace {TraceId}.{Stack}")]
    public static partial void Failed(
        ILogger logger, string method, string tenant, string failure, string? traceId, string? stack);

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Warning,
        Message = "{Method} refused a token for tenant {Tenant}, which is not a UUID in lower case.")]
    public static partial void TenantRefused(ILogger logger, string method, string tenant);

    [LoggerMessage(
        EventId = 6,
        Level = LogLevel.Warning,
        Message = "Refused a call to {Method}: the {Limit} limit of {Calls} calls at once is reached, "
            + "sub {Caller}, tenant {Tenant}. Trace {TraceId}. Lines left out before this one: {LeftOut}")]
    public static partial void OverLimit(
        ILogger logger,
        string method,
        string limit,
        int calls,
        string caller,
        string tenant,
        string? traceId,
        long leftOut);

    [LoggerMessage(
        EventId = 7,
        Level = LogLevel.Warning,
        Message = "Refused a lock: {Reason}, sub {Caller}, tenant {Tenant}, jti {TokenId}. Trace {TraceId}. "
            + "Lines left out before this one: {LeftOut}")]
    public static partial void LockRefused(
        ILogger logger,
        string reason,
        string caller,
        string tenant,
        string tokenId,
        string? traceId,
        long leftOut);

    [LoggerMessage(
        EventId = 8,
        Level = LogLevel.Warning,
        Message = "{Method} for tenant {Tenant} answered DEADLINE_EXCEEDED. Failure: {Failure}. Trace {TraceId}.")]
    public static partial void TimeLimit(
        ILogger logger, string method, string tenant, string failure, string? traceId);
}
