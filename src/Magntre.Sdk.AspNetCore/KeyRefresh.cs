using Magntre.Sdk.Tokens;
using Microsoft.Extensions.Hosting;

namespace Magntre.Sdk.AspNetCore;

internal sealed class CheckPlacement
{
    public bool Placed { get; set; }
}

internal sealed class KeyRefresh(RefreshingVerifier verifier, CheckPlacement check) : BackgroundService
{
    public override Task StartAsync(CancellationToken cancellationToken) =>
        check.Placed
            ? base.StartAsync(cancellationToken)
            : throw new InvalidOperationException(
                "AddPlatformTokens() was called without UsePlatformTokens(), so calls would not be checked.");

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => verifier.RunAsync(stoppingToken);
}
