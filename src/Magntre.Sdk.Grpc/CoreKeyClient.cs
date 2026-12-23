using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using Magntre.Platform.V1;

namespace Magntre.Sdk.Grpc;

[SupportedOSPlatform("linux")]
public sealed class CoreKeyClient
{
    private const int MaxAnswerBytes = 64 * 1024;

    private readonly CoreConnection core;

    public CoreKeyClient(string host, int port, X509Certificate2Collection coreAuthorities) =>
        core = new(host, port, coreAuthorities);

    public Task<string> FetchAsync(CancellationToken cancellation) =>
        core.CallAsync(MaxAnswerBytes, async channel =>
        {
            using var call = new KeyService.KeyServiceClient(channel)
                .GetKeysAsync(new GetKeysRequest(), cancellationToken: cancellation);
            var answer = await call.ResponseAsync;
            return answer.Jwks;
        });
}
