using System.Net;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using Grpc.Net.Client;
using Magntre.Platform.V1;
using Magntre.Sdk.Tokens;

namespace Magntre.Sdk.Grpc;

[SupportedOSPlatform("linux")]
public sealed class CoreKeyClient
{
    private const int MaxAnswerBytes = 64 * 1024;

    private readonly Uri address;
    private readonly TlsClientProfile tls;

    public CoreKeyClient(string host, int port, X509Certificate2Collection coreAuthorities)
    {
        ArgumentException.ThrowIfNullOrEmpty(host);
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            throw new ArgumentException("A DNS name or an IP address.", nameof(host));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        address = new UriBuilder(Uri.UriSchemeHttps, host, port).Uri;
        tls = new(coreAuthorities);
    }

    public async Task<string> FetchAsync(CancellationToken cancellation)
    {
        using var handler = new SocketsHttpHandler
        {
            SslOptions = tls.Options(address.IdnHost),
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false,
        };
        using var channel = GrpcChannel.ForAddress(address, new GrpcChannelOptions
        {
            HttpHandler = handler,
            MaxReceiveMessageSize = MaxAnswerBytes,
            ThrowOperationCanceledOnCancellation = true,
        });
        using var call = new KeyService.KeyServiceClient(channel)
            .GetKeysAsync(new GetKeysRequest(), cancellationToken: cancellation);
        var answer = await call.ResponseAsync;
        return answer.Jwks;
    }
}
