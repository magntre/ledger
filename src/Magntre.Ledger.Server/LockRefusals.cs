using System.Diagnostics;
using System.Diagnostics.Metrics;
using Magntre.Sdk.AspNetCore;
using Magntre.Sdk.Tokens;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server;

internal sealed class LockRefusals(ILogger<LockRefusals> logger, IMeterFactory meters, TimeProvider time)
{
    internal const string CounterName = "magntre.ledger.lock.refusals";

    private readonly Counter<long> counter = meters.Create(CallLimits.MeterName).CreateCounter<long>(CounterName);
    private readonly LineLimit[] limits = [.. Enum.GetValues<LockRefusal>().Select(_ => new LineLimit(time))];

    public void Record(LockRefusal reason, TokenClaims claims)
    {
        var code = LedgerGrpcService.CodeOf(reason);
        counter.Add(1, new KeyValuePair<string, object?>("reason", code));
        if (limits[(int)reason].TryTake(out var leftOut))
        {
            var trace = Activity.Current?.TraceId.ToString();
            ServeLog.LockRefused(logger, code, claims.Subject, claims.Tenant, claims.TokenId, trace, leftOut);
        }
    }
}
