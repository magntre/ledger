using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Grpc.Core;
using Grpc.Net.Client;
using Magntre.Sdk.AspNetCore.Tests.Protos;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.AspNetCore.Tests;

public sealed class PluginHost : IAsyncLifetime
{
    public const long Now = 1_800_000_000;

    private readonly TestCertificate serverAuthority = TestCertificate.Root();
    private readonly TestCertificate callerAuthority = TestCertificate.Root();
    private readonly Signer signer = new();
    private WebApplication? application;
    private int served;

    internal TestClock Clock { get; } = TestClock.AtSecond(Now);

    internal CapturedLog Log { get; } = new();

    internal Func<CancellationToken, Task<string>>? FetchKeys { get; init; }

    internal TestCertificate Caller() => callerAuthority.Caller();

    public int Served => Volatile.Read(ref served);

    public int Port { get; private set; }

    public int PlainPort { get; private set; }

    public async ValueTask InitializeAsync()
    {
        var profile = new TlsServerProfile(
            serverAuthority.Listener().WithPrivateKey(),
            [serverAuthority.Certificate],
            [callerAuthority.Certificate]);
        var builder = Builder(Log);
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddSingleton(this);
        builder.Services.AddGrpc();
        builder.Services.AddPlatformTokens(
            new TokenVerifier("issuer", "audience", Clock),
            FetchKeys ?? (_ => Task.FromResult($$"""{"keys":[{{signer.Jwk}}]}""")));
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(IPAddress.Loopback, 0, listener => listener.UsePlatformTls(profile));
            kestrel.Listen(IPAddress.Loopback, 0, listener => listener.Protocols = HttpProtocols.Http2);
        });
        application = builder.Build();
        application.UsePlatformTokens();
        application.MapGrpcService<Echo>();
        application.MapGet("/plain", () =>
        {
            Interlocked.Increment(ref served);
            return "served";
        });
        await application.StartAsync();

        var addresses = application.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Select(address => new Uri(address)).ToArray();
        Port = addresses.Single(address => address.Scheme == Uri.UriSchemeHttps).Port;
        PlainPort = addresses.Single(address => address.Scheme == Uri.UriSchemeHttp).Port;
        if (FetchKeys is null)
        {
            var verifier = application.Services.GetRequiredService<RefreshingVerifier>();
            await Until(() => verifier.IsReady);
        }
    }

    internal static async Task Until(Func<bool> met)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        while (!met())
        {
            await Task.Delay(10, limit.Token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (application is not null)
        {
            await application.DisposeAsync();
        }

        signer.Dispose();
    }

    internal static WebApplicationBuilder Builder(CapturedLog log)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders().AddProvider(log).SetMinimumLevel(LogLevel.Trace);
        return builder;
    }

    internal string Token(long issuedAt = Now, long expires = Now + 60, X509Certificate2? boundTo = null)
    {
        var confirmation = boundTo is null
            ? string.Empty
            : $$""","cnf":{"x5t#S384":"{{Base64Url.EncodeToString(SHA384.HashData(boundTo.RawData))}}"}""";
        return signer.Authorization(Signer.Claims(issuedAt, expires, confirmation));
    }

    internal HttpMessageHandler Handler(TestCertificate? caller = null) => new SocketsHttpHandler
    {
        SslOptions = new TlsClientProfile([serverAuthority.Certificate], caller?.WithPrivateKey())
            .Options("localhost"),
    };

    internal GrpcChannel Channel(TestCertificate? caller = null) =>
        GrpcChannel.ForAddress($"https://localhost:{Port}", new GrpcChannelOptions
        {
            HttpHandler = Handler(caller),
            DisposeHttpClient = true,
        });

    private sealed class Echo(PluginHost host) : Service.ServiceBase
    {
        public override Task<Reply> Call(Request request, ServerCallContext context)
        {
            Interlocked.Increment(ref host.served);
            return Task.FromResult(new Reply { Tenant = context.TokenClaims().Tenant });
        }

        public override async Task Chat(
            IAsyncStreamReader<Request> requestStream,
            IServerStreamWriter<Reply> responseStream,
            ServerCallContext context)
        {
            Interlocked.Increment(ref host.served);
            while (await requestStream.MoveNext(context.CancellationToken))
            {
                await responseStream.WriteAsync(new Reply { Tenant = context.TokenClaims().Tenant });
            }
        }
    }
}
