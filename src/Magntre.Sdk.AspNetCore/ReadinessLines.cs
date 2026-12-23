using Magntre.Sdk.Tokens;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.AspNetCore;

internal sealed class ReadinessLines(
    RefreshingVerifier verifier,
    TimeProvider time,
    ILogger<RefreshingVerifier> logger)
    : BackgroundService
{
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        bool? said = null;
        while (true)
        {
            await Task.Delay(LookEvery, time, stoppingToken);
            var ready = verifier.IsReady;
            if (ready == said)
            {
                continue;
            }

            said = ready;
            if (ready)
            {
                TokenLog.Ready(logger);
            }
            else
            {
                TokenLog.NotReady(logger);
            }
        }
    }
}
