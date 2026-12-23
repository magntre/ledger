using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server;

internal sealed record LoadedCertificate(string Variable, string Subject, DateTime Ends);

internal sealed class CertificateExpiryCheck(
    IReadOnlyList<LoadedCertificate> certificates,
    TimeProvider time,
    ILogger<CertificateExpiryCheck> logger)
    : BackgroundService
{
    public static readonly TimeSpan WarnWithin = TimeSpan.FromDays(30);
    private static readonly TimeSpan LookEvery = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            var nextLook = Task.Delay(LookEvery, time, stoppingToken);
            var now = time.GetUtcNow().UtcDateTime;
            foreach (var certificate in certificates.Where(certificate => certificate.Ends - now < WarnWithin))
            {
                ServeLog.CertificateEnding(
                    logger, certificate.Variable, WarnWithin.Days, certificate.Ends, certificate.Subject);
            }

            await nextLook;
        }
    }
}
