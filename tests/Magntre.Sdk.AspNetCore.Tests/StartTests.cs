using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Magntre.Sdk.AspNetCore.Tests;

public sealed class StartTests
{
    [Fact]
    public async Task AHostThatDoesNotPlaceTheCheckDoesNotStart()
    {
        using var log = new CapturedLog();
        var builder = PluginHost.Builder(log);
        builder.Services.AddPlatformTokens(
            new TokenVerifier("issuer", "audience", TimeProvider.System), _ => Task.FromResult(string.Empty));
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        await using var application = builder.Build();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => application.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains("UsePlatformTokens()", failure.Message, StringComparison.Ordinal);
    }
}
