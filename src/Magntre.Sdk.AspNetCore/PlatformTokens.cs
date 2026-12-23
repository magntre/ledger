using System.Runtime.Versioning;
using Grpc.Core;
using Magntre.Sdk.Tokens;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.AspNetCore;

[SupportedOSPlatform("linux")]
public static class PlatformTokens
{
    public static IServiceCollection AddPlatformTokens(
        this IServiceCollection services,
        TokenVerifier verifier,
        Func<CancellationToken, Task<string>> fetchKeys)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(fetchKeys);

        services.TryAddSingleton(TimeProvider.System);
        services.AddMetrics();
        services.AddSingleton(provider =>
        {
            var logger = provider.GetRequiredService<ILogger<RefreshingVerifier>>();
            return new RefreshingVerifier(
                verifier, fetchKeys, failure => TokenLog.KeyFetchFailed(logger, failure.Message));
        });
        services.AddSingleton<TokenRefusals>();
        services.AddSingleton<CheckPlacement>();
        services.AddHostedService<KeyRefresh>();
        services.AddHostedService<ReadinessLines>();
        return services;
    }

    public static IApplicationBuilder UsePlatformTokens(this IApplicationBuilder application)
    {
        ArgumentNullException.ThrowIfNull(application);

        application.ApplicationServices.GetRequiredService<CheckPlacement>().Placed = true;
        return application.UseMiddleware<TokenCheck>();
    }

    public static TokenClaims TokenClaims(this ServerCallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.GetHttpContext().Features.Get<TokenClaims>()
            ?? throw new InvalidOperationException("This call did not pass UsePlatformTokens().");
    }
}
