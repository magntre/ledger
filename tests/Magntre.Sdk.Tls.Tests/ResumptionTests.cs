using System.Net;
using System.Net.Security;
using System.Net.Sockets;

namespace Magntre.Sdk.Tls.Tests;

public sealed class ResumptionTests : IDisposable
{
    private readonly DirectoryInfo files = OpenSsl.Files();

    public void Dispose() => files.Delete(recursive: true);

    [Theory]
    [InlineData(false, "New, TLSv1.3")]
    [InlineData(true, "Reused, TLSv1.3")]
    public async Task TheListenerResumesNothingThatABareOneWould(bool bare, string second)
    {
        using var limit = Handshake.Limit();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var profile = Pki.Listener();
        var session = Path.Combine(files.FullName, "session");
        var said = "";

        foreach (var sessionOption in new[] { "-sess_out", "-sess_in" })
        {
            using var client = OpenSsl.Client(
                "-connect", $"127.0.0.1:{port}", "-groups", "MLKEM1024", "-ign_eof", sessionOption, session);
            using var accepted = await listener.AcceptTcpClientAsync(limit.Token);
            await using var stream = new SslStream(accepted.GetStream());
            var options = profile.NewConnection().Options;
            if (bare)
            {
                options.AllowTlsResume = true;
                options.CipherSuitesPolicy = null;
                options.ClientCertificateRequired = false;
                options.RemoteCertificateValidationCallback = null;
            }

            await stream.AuthenticateAsServerAsync(options, limit.Token);
            await stream.ShutdownAsync();
            accepted.Close();
            said = await client.ExitAsync(limit.Token);
        }

        Assert.Contains(second, said, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task TheClientResumesNothingThatABareOneWould(bool bare, int hits)
    {
        using var limit = Handshake.Limit();
        using var server = OpenSsl.Server(
            "-accept", "127.0.0.1:0", "-naccept", "2", "-www", "-groups", "MLKEM1024",
            "-cert", Path.Combine(files.FullName, "server.pem"),
            "-key", Path.Combine(files.FullName, "server.key"));
        var port = await server.ListeningPortAsync(limit.Token);
        var profile = Pki.Client();

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var connecting = new TcpClient();
            await connecting.ConnectAsync(IPAddress.Loopback, port, limit.Token);
            await using var stream = new SslStream(connecting.GetStream());
            var options = profile.Options("localhost");
            if (bare)
            {
                options.AllowTlsResume = true;
                options.CipherSuitesPolicy = null;
                options.RemoteCertificateValidationCallback = null;
            }

            await stream.AuthenticateAsClientAsync(options, limit.Token);
            await stream.WriteAsync("GET / HTTP/1.0\r\n\r\n"u8.ToArray(), limit.Token);
            await stream.CopyToAsync(Stream.Null, limit.Token);
        }

        Assert.Contains($"{hits} session cache hits", await server.ExitAsync(limit.Token), StringComparison.Ordinal);
    }
}
