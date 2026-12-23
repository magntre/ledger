using System.Diagnostics;
using System.Security.Cryptography.X509Certificates;

namespace Magntre.Sdk.Tls.Tests;

internal sealed class OpenSsl : IDisposable
{
    private readonly Process process;

    private OpenSsl(string[] arguments)
    {
        var start = new ProcessStartInfo("openssl", arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        process = Process.Start(start)!;
        Errors = process.StandardError.ReadToEndAsync();
    }

    public Task<string> Errors { get; }

    public static DirectoryInfo Files()
    {
        var folder = Directory.CreateTempSubdirectory("tls");
        var server = Pki.Server.WithPrivateKey();
        File.WriteAllText(Path.Combine(folder.FullName, "server.pem"), server.ExportCertificatePem());
#pragma warning disable SYSLIB5006
        File.WriteAllText(
            Path.Combine(folder.FullName, "server.key"), server.GetMLDsaPrivateKey()!.ExportPkcs8PrivateKeyPem());
#pragma warning restore SYSLIB5006
        return folder;
    }

    public static OpenSsl Client(params string[] arguments)
    {
        var client = new OpenSsl(["s_client", .. arguments]);
        client.process.StandardInput.Close();
        return client;
    }

    public static OpenSsl Server(params string[] arguments) => new(["s_server", .. arguments]);

    public async Task<int> ListeningPortAsync(CancellationToken cancellation)
    {
        while (await process.StandardOutput.ReadLineAsync(cancellation) is { } line)
        {
            if (line.StartsWith("ACCEPT ", StringComparison.Ordinal))
            {
                return int.Parse(line[(line.LastIndexOf(':') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        throw new InvalidOperationException($"openssl did not listen: {await Errors}");
    }

    public async Task<string> ExitAsync(CancellationToken cancellation)
    {
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(cancellation);
        await process.WaitForExitAsync(cancellation);
        return await output + await Errors;
    }

    public void Dispose()
    {
        process.Kill();
        process.Dispose();
    }
}
