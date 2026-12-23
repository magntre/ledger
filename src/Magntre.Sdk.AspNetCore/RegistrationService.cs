using Magntre.Sdk.Tokens;
using Microsoft.Extensions.Hosting;

namespace Magntre.Sdk.AspNetCore;

internal sealed class RegistrationService(RecurringRegistration registration, IHostApplicationLifetime lifetime)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var waiting = lifetime.ApplicationStarted.Register(started.SetResult);
        await started.Task.WaitAsync(stoppingToken);
        await registration.RunAsync(stoppingToken);
    }
}
