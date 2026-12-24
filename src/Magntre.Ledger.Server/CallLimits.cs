using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Threading.RateLimiting;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Magntre.Sdk.AspNetCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server;

internal sealed class CallLimits(ILogger<CallLimits> logger, IMeterFactory meters, TimeProvider time)
    : Interceptor, IDisposable
{
    public const int MaxCalls = 40;
    public const int MaxCallsOfACaller = 20;
    public const int MaxCallsOfATenant = 10;
    internal const string MeterName = "Magntre.Ledger";
    internal const string CounterName = "magntre.ledger.limit.refusals";

    private readonly Counter<long> refusals = meters.Create(MeterName).CreateCounter<long>(CounterName);
    private readonly ConcurrencyLimiter server = new(Permits(MaxCalls));
    private readonly PartitionedRateLimiter<string> callers = Each(MaxCallsOfACaller);
    private readonly PartitionedRateLimiter<string> tenants = Each(MaxCallsOfATenant);
    private readonly Bound ofServer = new("server", MaxCalls, new(time));
    private readonly Bound ofCaller = new("caller", MaxCallsOfACaller, new(time));
    private readonly Bound ofTenant = new("tenant", MaxCallsOfATenant, new(time));

    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        var claims = context.TokenClaims();
        using var admitted = Enter(claims.Subject, claims.Tenant, out var reached);
        if (admitted is null)
        {
            Record(reached!, context.Method, claims.Subject, claims.Tenant);
            throw new RpcException(new Status(
                StatusCode.ResourceExhausted, "The ledger has too many calls at once. Send the call again after a wait."));
        }

        return await continuation(request, context);
    }

    internal IDisposable? Enter(string caller, string tenant, out Bound? reached)
    {
        var slots = new Slots();
        reached = !slots.Take(tenants.AttemptAcquire(tenant)) ? ofTenant
            : !slots.Take(callers.AttemptAcquire(caller)) ? ofCaller
            : !slots.Take(server.AttemptAcquire()) ? ofServer
            : null;
        if (reached is null)
        {
            return slots;
        }

        slots.Dispose();
        return null;
    }

    public void Dispose()
    {
        server.Dispose();
        callers.Dispose();
        tenants.Dispose();
    }

    private void Record(Bound reached, string method, string caller, string tenant)
    {
        refusals.Add(1, new KeyValuePair<string, object?>("limit", reached.Name));
        if (reached.Lines.TryTake(out var leftOut))
        {
            var trace = Activity.Current?.TraceId.ToString();
            ServeLog.OverLimit(logger, method, reached.Name, reached.Calls, caller, tenant, trace, leftOut);
        }
    }

    private static ConcurrencyLimiterOptions Permits(int calls) => new() { PermitLimit = calls, QueueLimit = 0 };

    private static PartitionedRateLimiter<string> Each(int calls) =>
        PartitionedRateLimiter.Create<string, string>(
            key => RateLimitPartition.GetConcurrencyLimiter(key, _ => Permits(calls)));

    internal sealed record Bound(string Name, int Calls, LineLimit Lines);

    private sealed class Slots : IDisposable
    {
        private readonly List<RateLimitLease> leases = new(3);

        public bool Take(RateLimitLease lease)
        {
            leases.Add(lease);
            return lease.IsAcquired;
        }

        public void Dispose() => leases.ForEach(lease => lease.Dispose());
    }
}
