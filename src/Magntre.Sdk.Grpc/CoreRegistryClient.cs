using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using global::Grpc.Core;
using Magntre.Platform.V1;
using Magntre.Sdk.Tokens;

namespace Magntre.Sdk.Grpc;

[SupportedOSPlatform("linux")]
public sealed class CoreRegistryClient
{
    private const int MaxAnswerBytes = 64 * 1024;

    private readonly CoreConnection core;
    private readonly Metadata headers;
    private readonly RegisterRequest request;

    public CoreRegistryClient(
        string host,
        int port,
        X509Certificate2Collection coreAuthorities,
        CallerSecret secret,
        string target,
        IReadOnlyList<TargetScope> scopes)
    {
        core = new(host, port, coreAuthorities);
        ArgumentNullException.ThrowIfNull(secret);
        ArgumentException.ThrowIfNullOrEmpty(target);
        ArgumentNullException.ThrowIfNull(scopes);
        headers = new() { { "authorization", secret.Authorization } };
        request = new() { Target = target };
        request.Scopes.AddRange(scopes.Select(scope => new Scope { Name = scope.Name, Methods = { scope.Methods } }));
    }

    public Task<IReadOnlyList<string>> RegisterAsync(CancellationToken cancellation) =>
        core.CallAsync<IReadOnlyList<string>>(MaxAnswerBytes, async channel =>
        {
            using var call = new RegistryService.RegistryServiceClient(channel)
                .RegisterAsync(request, headers, cancellationToken: cancellation);
            try
            {
                var answer = await call.ResponseAsync;
                return [.. answer.IgnoredScopes];
            }
            catch (Exception failure) when (
                failure is RpcException or OperationCanceledException && !cancellation.IsCancellationRequested)
            {
                throw Refusal(call.GetStatus(), failure);
            }
        });

    private static RegistrationException Refusal(Status status, Exception cause) => new(
        status.StatusCode.ToString(),
        status.Detail,
        status.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded or StatusCode.Internal,
        cause);
}
