using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.AspNetCore.Tests;

public sealed class RegistrationTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly CapturedLog log = new();

    public void Dispose() => log.Dispose();

    private static CancellationToken Test => TestContext.Current.CancellationToken;

    private WebApplication Host(Func<IServiceProvider, CancellationToken, Task<IReadOnlyList<string>>> register)
    {
        var builder = PluginHost.Builder(log);
        WebApplication? application = null;
        builder.Services.AddPlatformRegistration("records", cancellation => register(application!.Services, cancellation));
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        application = builder.Build();
        return application;
    }

    [Fact]
    public async Task TheHostRegistersOnceItHasStartedAndSaysSo()
    {
        var asked = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var application = Host((services, _) =>
        {
            asked.TrySetResult(services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.IsCancellationRequested);
            return Task.FromResult<IReadOnlyList<string>>([]);
        });

        await application.StartAsync(Test);

        Assert.True(await asked.Task.WaitAsync(Limit, Test));
        await application.StopAsync(Test);
        var line = Assert.Single(log.Lines, line => line.Category == typeof(RecurringRegistration).FullName);
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Contains("accepted the registration of target records", line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StoppingTheHostCancelsARegistrationInProgress()
    {
        var asked = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var application = Host((_, cancellation) =>
        {
            asked.TrySetResult(cancellation);
            return new TaskCompletionSource<IReadOnlyList<string>>().Task;
        });
        await application.StartAsync(Test);
        var call = await asked.Task.WaitAsync(Limit, Test);

        await application.StopAsync(Test).WaitAsync(Limit, Test);

        Assert.True(call.IsCancellationRequested);
    }

    public static TheoryData<int, LogLevel, string> Events => new()
    {
        { 0, LogLevel.Information, "The platform core accepted the registration of target records." },
        {
            1,
            LogLevel.Warning,
            "The registration of target records with the platform core failed with status Unavailable. Last accepted: 2027-01-15 08:00:00Z. Cause: stopping"
        },
        {
            2,
            LogLevel.Warning,
            "The registration of target records with the platform core failed with status none. Last accepted: not since the server started. Cause: unreachable"
        },
        {
            3,
            LogLevel.Warning,
            "The platform core ignores these scopes of target records, which its configuration does not list: post, lock."
        },
        { 4, LogLevel.Information, "The platform core ignores no scope of target records any more." },
    };

    [Theory]
    [MemberData(nameof(Events), DisableDiscoveryEnumeration = true)]
    public void EachEventIsOneLine(int which, LogLevel level, string text)
    {
        RegistrationEvent[] events =
        [
            new Registered(),
            new RegistrationFailed("Unavailable", "stopping", DateTimeOffset.FromUnixTimeSeconds(1_800_000_000)),
            new RegistrationFailed(null, "unreachable", null),
            new IgnoredScopesChanged(["post", "lock"]),
            new IgnoredScopesChanged([]),
        ];

        RegistrationLog.Write(log.CreateLogger("registration"), "records", events[which]);

        var line = Assert.Single(log.Lines);
        Assert.Equal(level, line.Level);
        Assert.Equal(text, line.Text.TrimEnd());
    }
}
