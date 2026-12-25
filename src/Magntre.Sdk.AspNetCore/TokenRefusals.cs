using System.Diagnostics.Metrics;
using Magntre.Sdk.Tokens;
using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.AspNetCore;

internal sealed class TokenRefusals
{
    internal const string MeterName = "Magntre.Sdk";
    internal const string CounterName = "magntre.token.refusals";

    private readonly ILogger<TokenRefusals> logger;
    private readonly Counter<long> counter;
    private readonly LineLimit[] limits;
    private readonly LineLimit notPlatformTls;

    public TokenRefusals(ILogger<TokenRefusals> logger, IMeterFactory meters, TimeProvider time)
    {
        this.logger = logger;
        counter = meters.Create(MeterName).CreateCounter<long>(CounterName);
        limits = [.. Enum.GetValues<RefusalReason>().Select(_ => new LineLimit(time))];
        notPlatformTls = new(time);
    }

    public void Record(Refused refused, string? method)
    {
        var reason = refused.Reason.Name();
        counter.Add(1, new KeyValuePair<string, object?>("reason", reason));
        if (!limits[(int)refused.Reason].TryTake(out var leftOut))
        {
            return;
        }

        var called = method ?? "(no gRPC method)";
        switch (refused)
        {
            case RefusedAfterSignature { IssuedAt: { } issuedAt, Expires: { } expires } signed:
                TokenLog.RefusedForTime(
                    logger, reason, called, signed.Subject, signed.TokenId, issuedAt, expires, leftOut);
                break;
            case RefusedAfterSignature { Dimensions.Count: > 0 } signed:
                TokenLog.RefusedForRestriction(
                    logger,
                    reason,
                    called,
                    signed.Subject,
                    signed.TokenId,
                    string.Join(' ', signed.Dimensions),
                    leftOut);
                break;
            case RefusedAfterSignature signed:
                TokenLog.RefusedSigned(logger, reason, called, signed.Subject, signed.TokenId, leftOut);
                break;
            default:
                TokenLog.Refused(logger, reason, called, leftOut);
                break;
        }
    }

    public void NotPlatformTls()
    {
        if (notPlatformTls.TryTake(out var leftOut))
        {
            TokenLog.NotPlatformTls(logger, leftOut);
        }
    }
}
