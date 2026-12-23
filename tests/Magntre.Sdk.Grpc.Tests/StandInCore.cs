using System.Net;
using System.Security.Cryptography.X509Certificates;
using global::Grpc.Core;
using Magntre.Platform.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.Grpc.Tests;

public sealed class StandInCore : IAsyncLifetime
{
    private readonly TestCertificate authority = TestCertificate.Root();
    private WebApplication? application;
    private int connections;

    public StandInCore() => Authorities = [authority.Certificate];

    public X509Certificate2Collection Authorities { get; }

    public int Port { get; private set; }

    public int Connections => Volatile.Read(ref connections);

    public Func<CancellationToken, Task<string>> Answer { get; set; } = _ => Task.FromResult(string.Empty);

    internal Func<RegisterRequest, ServerCallContext, Task<RegisterResponse>> Registry { get; set; } =
        (_, _) => Task.FromResult(new RegisterResponse());

    public async ValueTask InitializeAsync()
    {
        var profile = new TlsServerProfile(
            authority.Listener().WithPrivateKey(), Authorities, [TestCertificate.Root().Certificate]);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddGrpc();
        builder.Services.AddSingleton(this);
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listener =>
        {
            listener.Protocols = HttpProtocols.Http2;
            listener.UseHttps(new TlsHandshakeCallbackOptions
            {
                OnConnection = _ =>
                {
                    Interlocked.Increment(ref connections);
                    return ValueTask.FromResult(profile.NewConnection().Options);
                },
            });
        }));
        application = builder.Build();
        application.MapGrpcService<Keys>();
        application.MapGrpcService<Targets>();
        await application.StartAsync();
        var bound = application.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        Port = new Uri(bound.Addresses.Single()).Port;
    }

    public async ValueTask DisposeAsync()
    {
        if (application is not null)
        {
            await application.DisposeAsync();
        }
    }

    private sealed class Keys(StandInCore core) : KeyService.KeyServiceBase
    {
        public override async Task<GetKeysResponse> GetKeys(GetKeysRequest request, ServerCallContext context) =>
            new() { Jwks = await core.Answer(context.CancellationToken) };
    }

    private sealed class Targets(StandInCore core) : RegistryService.RegistryServiceBase
    {
        public override Task<RegisterResponse> Register(RegisterRequest request, ServerCallContext context) =>
            core.Registry(request, context);
    }
}
