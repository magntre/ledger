using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Magntre.Ledger.Persistence;

namespace Magntre.Ledger.Server.Tests;

public sealed class ServerProcessTests
{
    private const string NoUsableCipher = """
        openssl_conf = init

        [init]
        alg_section = algorithms

        [algorithms]
        default_properties = fips=yes

        """;

    [Fact]
    public async Task The_program_connects_nowhere_when_the_TLS_rules_cannot_be_applied()
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var configuration = Path.Combine(folder.FullName, "openssl.cnf");
            await File.WriteAllTextAsync(configuration, NoUsableCipher, limit.Token);
            var start = new ProcessStartInfo("dotnet", [typeof(CommandLine).Assembly.Location, "check"])
            {
                RedirectStandardError = true,
                Environment =
                {
                    ["OPENSSL_CONF"] = configuration,
                    [SchemaLockRequest.ConnectionVariable] = $"Host=127.0.0.1;Port={port};Database=ledger;Username=magntre_server",
                },
            };
            using var process = Process.Start(start)!;
            var error = await process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);

            Assert.StartsWith("refused (environment): the TLS rules could not be applied", error, StringComparison.Ordinal);
            Assert.Equal(CommandLine.Refused, process.ExitCode);
            Assert.False(listener.Pending());
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
