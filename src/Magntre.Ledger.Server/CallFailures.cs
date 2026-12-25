using System.Diagnostics;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Magntre.Ledger.Persistence;
using Magntre.Sdk.AspNetCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server;

internal sealed class CallFailures(ILogger<CallFailures> logger) : Interceptor
{
    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        try
        {
            return await continuation(request, context);
        }
        catch (Exception) when (context.CancellationToken.IsCancellationRequested)
        {
            throw new RpcException(new Status(StatusCode.Cancelled, string.Empty));
        }
        catch (Exception failure) when (failure is not RpcException)
        {
            var tenant = context.TokenClaims().Tenant;
            var trace = Activity.Current?.TraceId.ToString();
            if (DatabaseFailure.IsTimeLimit(failure))
            {
                ServeLog.TimeLimit(logger, context.Method, tenant, DatabaseFailure.Kind(failure), trace);
                throw new RpcException(new Status(StatusCode.DeadlineExceeded, "The ledger's time limit stopped the work."));
            }

            if (DatabaseFailure.IsUnavailable(failure))
            {
                ServeLog.Unavailable(logger, context.Method, tenant, DatabaseFailure.Kind(failure), trace);
                throw new RpcException(new Status(StatusCode.Unavailable, "The database did not answer. Send the call again."));
            }

            var stack = $"{Environment.NewLine}{failure.GetBaseException().StackTrace}";
            ServeLog.Failed(logger, context.Method, tenant, DatabaseFailure.Kind(failure), trace, stack);
            throw new RpcException(new Status(StatusCode.Internal, string.Empty));
        }
    }
}
