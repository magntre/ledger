using Magntre.Sdk.Tokens;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.AspNetCore;

public static class PlatformRegistration
{
    public static IServiceCollection AddPlatformRegistration(
        this IServiceCollection services,
        string target,
        Func<CancellationToken, Task<IReadOnlyList<string>>> register)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrEmpty(target);
        ArgumentNullException.ThrowIfNull(register);

        services.TryAddSingleton(TimeProvider.System);
        services.AddHostedService(provider =>
        {
            var logger = provider.GetRequiredService<ILogger<RecurringRegistration>>();
            var registration = new RecurringRegistration(
                register,
                happened => RegistrationLog.Write(logger, target, happened),
                provider.GetRequiredService<TimeProvider>());
            return new RegistrationService(registration, provider.GetRequiredService<IHostApplicationLifetime>());
        });
        return services;
    }
}
