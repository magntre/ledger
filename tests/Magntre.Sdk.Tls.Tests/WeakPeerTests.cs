using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

namespace Magntre.Sdk.Tls.Tests;

public sealed class WeakPeerTests : IDisposable
{
    private const string Allowed = "-tls1_3 -groups MLKEM1024 -ciphersuites TLS_AES_256_GCM_SHA384";

    private readonly DirectoryInfo files = OpenSsl.Files();

    public void Dispose() => files.Delete(recursive: true);

    [Theory]
    [InlineData(Allowed, null)]
    [InlineData("-tls1_3 -groups X25519", "no suitable key share")]
    [InlineData("-tls1_3 -groups X25519MLKEM768", "no suitable key share")]
    [InlineData("-tls1_2", "unsupported protocol")]
    [InlineData("-tls1_3 -groups MLKEM1024 -ciphersuites TLS_AES_128_GCM_SHA256", "no shared cipher")]
    public async Task TheListenerAcceptsOnlyTheAllowedClient(string offer, string? refusal)
    {
        using var limit = Handshake.Limit();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var client = OpenSsl.Client(["-connect", $"127.0.0.1:{port}", .. offer.Split(' ')]);
        using var accepted = await listener.AcceptTcpClientAsync(limit.Token);
        await using var stream = new SslStream(accepted.GetStream());

        var failure = await Handshake.FailureOf(
            stream.AuthenticateAsServerAsync(Pki.Listener().NewConnection().Options, limit.Token), accepted);

        AssertRefusal(refusal, failure?.ToString());
    }

    [Theory]
    [InlineData(Allowed, null)]
    [InlineData("-tls1_3 -groups X25519", "no suitable key share")]
    [InlineData("-tls1_3 -groups X25519MLKEM768", "no suitable key share")]
    [InlineData("-tls1_2", "unsupported protocol")]
    [InlineData("-tls1_3 -groups MLKEM1024 -ciphersuites TLS_AES_128_GCM_SHA256", "no shared cipher")]
    public async Task TheClientAcceptsOnlyTheAllowedServer(string offer, string? refusal)
    {
        using var limit = Handshake.Limit();
        using var server = OpenSsl.Server(
        [
            "-accept", "127.0.0.1:0", "-naccept", "1",
            "-cert", Path.Combine(files.FullName, "server.pem"),
            "-key", Path.Combine(files.FullName, "server.key"),
            .. offer.Split(' '),
        ]);
        using var connecting = new TcpClient();
        await connecting.ConnectAsync(IPAddress.Loopback, await server.ListeningPortAsync(limit.Token), limit.Token);
        await using var stream = new SslStream(connecting.GetStream());

        var failure = await Handshake.FailureOf(
            stream.AuthenticateAsClientAsync(Pki.Client().Options("localhost"), limit.Token), connecting);

        connecting.Close();
        var said = await server.ExitAsync(limit.Token);
        Assert.Equal(refusal is null, failure is null);
        AssertRefusal(refusal, refusal is null ? null : said);
    }

    private static void AssertRefusal(string? expected, string? actual)
    {
        if (expected is null)
        {
            Assert.Null(actual);
        }
        else
        {
            Assert.Contains(expected, actual, StringComparison.Ordinal);
        }
    }
}
