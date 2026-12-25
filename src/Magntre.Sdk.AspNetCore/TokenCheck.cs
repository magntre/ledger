using System.Globalization;
using System.Runtime.Versioning;
using Grpc.AspNetCore.Server;
using Grpc.Core;
using Magntre.Sdk.Tokens;
using Microsoft.AspNetCore.Http;

namespace Magntre.Sdk.AspNetCore;

[SupportedOSPlatform("linux")]
internal sealed class TokenCheck(RequestDelegate next, RefreshingVerifier verifier, TokenRefusals refusals)
{
    internal const string ReasonHeader = "magntre-token-reason";

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Features.Get<TlsServerConnection>() is not { } connection)
        {
            refusals.NotPlatformTls();
            Answer(context.Response, StatusCode.Internal);
            return;
        }

        var method = context.GetEndpoint()?.Metadata.GetMetadata<GrpcMethodMetadata>()?.Method.FullName;
        Verification verification;
        try
        {
            verification = await verifier.VerifyAsync(
                context.Request.Headers.Authorization.ToArray()!,
                method ?? string.Empty,
                connection.Caller,
                context.RequestAborted);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            return;
        }

        if (verification is Accepted accepted)
        {
            context.Features.Set(accepted.Claims);
            await next(context);
            return;
        }

        var refused = (Refused)verification;
        refusals.Record(refused, method);
        Answer(context.Response, StatusOf(refused.Reason));
        context.Response.Headers[ReasonHeader] = refused.Reason.Name();
    }

    internal static StatusCode StatusOf(RefusalReason reason) => reason switch
    {
        RefusalReason.KeySetUnavailable => StatusCode.Unavailable,
        RefusalReason.MethodNotListed or RefusalReason.RestrictionNotEnforced => StatusCode.PermissionDenied,
        _ => StatusCode.Unauthenticated,
    };

    private static void Answer(HttpResponse response, StatusCode status)
    {
        response.ContentType = "application/grpc";
        response.Headers["grpc-status"] = ((int)status).ToString(CultureInfo.InvariantCulture);
    }
}
