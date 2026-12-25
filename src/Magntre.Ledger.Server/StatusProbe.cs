using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Magntre.Sdk.Tokens;

namespace Magntre.Ledger.Server;

internal sealed record StatusRequest(IPEndPoint Listen, X509Certificate2 Certificate);

internal sealed record StatusResult(bool Serving, string Message);

internal static class StatusProbe
{
    public static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    public static IPEndPoint Local(IPEndPoint listen) =>
        listen.Address.Equals(IPAddress.Any) ? new(IPAddress.Loopback, listen.Port)
        : listen.Address.Equals(IPAddress.IPv6Any) ? new(IPAddress.IPv6Loopback, listen.Port)
        : listen;

    public static async Task<StatusResult> AskAsync(
        StatusRequest request,
        TimeProvider time,
        TimeSpan deadline,
        CancellationToken cancellationToken)
    {
        var address = Local(request.Listen);
        var presentsAnother = false;
        using var limit = new CancellationTokenSource(deadline, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        try
        {
            using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(address, either.Token);
            await using var stream = new SslStream(new NetworkStream(socket));
            var options = TlsClientProfile.Exactly(request.Certificate, () => presentsAnother = true);
            await stream.AuthenticateAsClientAsync(options, either.Token);
        }
        catch (OperationCanceledException)
        {
            return Down(cancellationToken.IsCancellationRequested
                ? $"{address}: interrupted"
                : $"{address}: no TLS handshake within {deadline.TotalSeconds:0} seconds");
        }
        catch (Exception failure) when (failure is SocketException or IOException or AuthenticationException)
        {
            return Down(presentsAnother
                ? $"{address} presents another certificate than the first one of {ServeSettings.CertificateVariable}: if the file was replaced, restart serve"
                : $"{address}: {failure.Message}");
        }

        var now = time.GetUtcNow().UtcDateTime;
        var from = request.Certificate.NotBefore.ToUniversalTime();
        var until = request.Certificate.NotAfter.ToUniversalTime();
        if (now < from)
        {
            return Down($"{address} presents a certificate that is not valid before {from:u}: check the clock of this machine");
        }

        return now > until
            ? Down($"{address} presents a certificate that expired {until:u}: renew it and restart serve")
            : new(true, $"ok: {address} presents the certificate of {ServeSettings.CertificateVariable}, which expires {until:u}");
    }

    private static StatusResult Down(string message) => new(false, message);
}
