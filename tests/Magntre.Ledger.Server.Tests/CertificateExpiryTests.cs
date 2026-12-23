using Magntre.Sdk.AspNetCore.Tests;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server.Tests;

public sealed class CertificateExpiryTests : IDisposable
{
    private readonly CapturedLog log = new();
    private readonly LoggerFactory loggers;
    private readonly TestClock clock = TestClock.AtSecond(1_800_000_000);

    public CertificateExpiryTests() => loggers = new([log]);

    public void Dispose()
    {
        loggers.Dispose();
        log.Dispose();
    }

    private LoadedCertificate Ending(string variable, TimeSpan fromNow) =>
        new(variable, $"CN={variable}", clock.GetUtcNow().UtcDateTime + fromNow);

    private CertificateExpiryCheck Check(params LoadedCertificate[] certificates) =>
        new(certificates, clock, loggers.CreateLogger<CertificateExpiryCheck>());

    private async Task Lines(int count)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        while (log.Lines.Count < count)
        {
            await Task.Delay(10, limit.Token);
        }
    }

    [Fact]
    public async Task A_certificate_that_has_ended_or_ends_within_30_days_is_warned_about()
    {
        using var check = Check(
            Ending("ended", TimeSpan.FromDays(-1)),
            Ending("later", TimeSpan.FromDays(30)),
            Ending("soon", TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1)));

        await check.StartAsync(TestContext.Current.CancellationToken);
        await Lines(2);
        await check.StopAsync(TestContext.Current.CancellationToken);

        Assert.All(log.Lines, line => Assert.Equal(LogLevel.Warning, line.Level));
        Assert.Equal(
            [
                "A certificate from ended has ended or ends within 30 days, on 2027-01-14 08:00:00Z: CN=ended. Replace it and restart the server.",
                "A certificate from soon has ended or ends within 30 days, on 2027-02-14 07:59:59Z: CN=soon. Replace it and restart the server.",
            ],
            log.Lines.Select(line => line.Text.TrimEnd()));
    }

    [Fact]
    public async Task The_certificates_are_looked_at_again_every_day()
    {
        using var check = Check(
            Ending("soon", TimeSpan.FromDays(10)),
            Ending("next", TimeSpan.FromDays(30) + TimeSpan.FromHours(1)));
        await check.StartAsync(TestContext.Current.CancellationToken);
        await Lines(1);

        Assert.Equal(TimeSpan.FromDays(1), clock.UntilNextTimer());
        clock.Advance(TimeSpan.FromDays(1));
        await Lines(3);
        await check.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, log.Lines.Count);
        Assert.Contains("from next", log.Lines[^1].Text, StringComparison.Ordinal);
    }
}
