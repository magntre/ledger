using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.AspNetCore.Tests;

public sealed class ReadinessTests : IDisposable
{
    private readonly Signer signer = new();
    private volatile bool coreUp;

    public void Dispose() => signer.Dispose();

    private static IReadOnlyList<Line> Readiness(PluginHost host) =>
        [.. host.Log.Lines.Where(line => line.Text.Contains("eady: ", StringComparison.Ordinal))];

    private static Task LetTimePass(PluginHost host, Func<bool> until) => PluginHost.Until(() =>
    {
        host.Clock.Advance(TimeSpan.FromSeconds(5));
        return until();
    });

    [Fact]
    public async Task AHostThatHasItsKeysSaysOnlyThatItIsReady()
    {
        await using var host = new PluginHost();
        await host.InitializeAsync();

        await LetTimePass(host, () => Readiness(host).Count > 0);

        Assert.StartsWith("Ready: ", Assert.Single(Readiness(host)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHostSaysWhetherItIsReadyAndThenEachChange()
    {
        await using var host = new PluginHost
        {
            FetchKeys = _ => coreUp
                ? Task.FromResult($$"""{"keys":[{{signer.Jwk}}]}""")
                : Task.FromException<string>(new IOException("down")),
        };
        await host.InitializeAsync();
        await LetTimePass(host, () => Readiness(host).Count == 1);
        coreUp = true;
        await LetTimePass(host, () => Readiness(host).Count == 2);
        coreUp = false;
        await LetTimePass(host, () => Readiness(host).Count == 3);
        coreUp = true;
        await LetTimePass(host, () => Readiness(host).Count == 4);

        const string Ready = "Ready: a usable key set of the platform core is held.";
        const string NotReady =
            "Not ready: no usable key set of the platform core is held, so every call is refused as KEY_SET_UNAVAILABLE.";
        Assert.Equal(
            [
                (LogLevel.Warning, NotReady),
                (LogLevel.Information, Ready),
                (LogLevel.Warning, NotReady),
                (LogLevel.Information, Ready),
            ],
            Readiness(host).Select(line => (line.Level, line.Text.TrimEnd())));
    }
}
