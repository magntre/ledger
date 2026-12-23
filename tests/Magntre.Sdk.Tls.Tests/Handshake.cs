using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;

namespace Magntre.Sdk.Tls.Tests;

internal static class Handshake
{
    public static CancellationTokenSource Limit()
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        return limit;
    }

    public static async Task<(Exception? Server, Exception? Client)> RunAsync(
        SslServerAuthenticationOptions server,
        SslClientAuthenticationOptions client)
    {
        using var limit = Limit();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var connecting = new TcpClient();
        await connecting.ConnectAsync((IPEndPoint)listener.LocalEndpoint, limit.Token);
        using var accepted = await listener.AcceptTcpClientAsync(limit.Token);
        await using var serverStream = new SslStream(accepted.GetStream());
        await using var clientStream = new SslStream(connecting.GetStream());

        var serverSide = FailureOf(serverStream.AuthenticateAsServerAsync(server, limit.Token), accepted);
        var clientSide = FailureOf(clientStream.AuthenticateAsClientAsync(client, limit.Token), connecting);

        return (await serverSide, await clientSide);
    }

    public static async Task<Exception?> FailureOf(Task handshake, TcpClient socket)
    {
        try
        {
            await handshake;
            return null;
        }
        catch (Exception failure) when (failure is AuthenticationException or IOException)
        {
            socket.Close();
            return failure;
        }
    }
}
