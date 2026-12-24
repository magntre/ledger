using System.Net;
using System.Net.Sockets;
using Grpc.AspNetCore.Server;
using Grpc.Core;
using Magntre.Sdk.AspNetCore;
using Magntre.Sdk.AspNetCore.Tests;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Magntre.Ledger.Server.Tests;

public sealed class ServeHostTests : IDisposable
{
    private readonly ServeFiles files = new();
    private readonly Signer signer = new();
    private readonly CapturedLog log = new();

    public void Dispose()
    {
        signer.Dispose();
        files.Dispose();
        log.Dispose();
    }

    private WebApplication Build(
        ServeSettings settings,
        Func<CancellationToken, Task<string>>? fetchKeys = null,
        Func<CancellationToken, Task<IReadOnlyList<string>>>? register = null) => ServeHost.Build(
        settings,
        fetchKeys ?? (_ => Task.FromResult($$"""{"keys":[{{signer.Jwk}}]}""")),
        register ?? (_ => Task.FromResult<IReadOnlyList<string>>([])),
        builder => builder.AddProvider(log).SetMinimumLevel(LogLevel.Information));

    private static async Task Until(Func<bool> met)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        while (!met())
        {
            await Task.Delay(10, limit.Token);
        }
    }

    private async Task<(int Status, string Reason)> CallAsync(Uri address, string? authorization)
    {
        using var handler = new SocketsHttpHandler
        {
            SslOptions = new TlsClientProfile([files.ServerAuthority.Certificate]).Options("localhost"),
        };
        using var client = new HttpClient(handler);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"https://localhost:{address.Port}/test.Service/Call"))
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("authorization", authorization);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.False(response.Headers.Contains("Server"));
        return (
            int.Parse(response.Headers.GetValues("grpc-status").Single(), System.Globalization.CultureInfo.InvariantCulture),
            response.Headers.GetValues("magntre-token-reason").Single());
    }

    private static async Task<WebApplication> BuildWithAsync(Func<WebApplication> build, params string[] variables)
    {
        foreach (var variable in variables)
        {
            System.Environment.SetEnvironmentVariable(variable, "http://127.0.0.1:0");
        }

        try
        {
            var application = build();
            await application.StartAsync(TestContext.Current.CancellationToken);
            return application;
        }
        finally
        {
            foreach (var variable in variables)
            {
                System.Environment.SetEnvironmentVariable(variable, null);
            }
        }
    }

    [Fact]
    public async Task One_TLS_listener_checks_every_request_whatever_the_environment_adds()
    {
        var settings = files.Load();
        await using var application = await BuildWithAsync(
            () => Build(settings), "Kestrel__Endpoints__Extra__Url", "ASPNETCORE_URLS");
        var address = new Uri(Assert.Single(application.Urls));
        await Until(() => application.Services.GetRequiredService<RefreshingVerifier>().IsReady);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        Assert.Equal("https", address.Scheme);
        Assert.Equal((16, "MISSING_TOKEN"), await CallAsync(address, null));
        Assert.Equal((16, "MALFORMED"), await CallAsync(address, "Bearer " + new string('a', 8192)));
        Assert.Equal((7, "METHOD_NOT_LISTED"), await CallAsync(address, signer.Authorization(Signer.Claims(now, now + 60))));

        using var plain = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"http://127.0.0.1:{address.Port}/"))
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        await Assert.ThrowsAsync<HttpRequestException>(() => plain.SendAsync(request, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_core_that_is_down_does_not_stop_the_start_and_every_call_is_refused()
    {
        await using var application = Build(
            files.Load(),
            _ => Task.FromException<string>(new IOException("down")),
            _ => Task.FromException<IReadOnlyList<string>>(new IOException("down")));
        await application.StartAsync(TestContext.Current.CancellationToken);
        await Until(() => log.Lines.Any(line => line.Text.Contains("registration of target audience", StringComparison.Ordinal)));

        Assert.Equal((14, "KEY_SET_UNAVAILABLE"), await CallAsync(new Uri(Assert.Single(application.Urls)), null));
    }

    [Fact]
    public async Task Every_method_the_server_maps_is_in_one_scope()
    {
        await using var application = Build(files.Load());

        var served = ((IEndpointRouteBuilder)application).DataSources
            .SelectMany(source => source.Endpoints)
            .Select(endpoint => endpoint.Metadata.GetMetadata<GrpcMethodMetadata>()?.Method)
            .OfType<IMethod>()
            .ToList();

        Assert.Equal(
            served.Select(method => method.FullName).Order(),
            LedgerScopes.All.SelectMany(scope => scope.Methods).Order());
        Assert.All(served, method => Assert.Equal(MethodType.Unary, method.Type));
    }

    [Fact]
    public async Task The_server_registers_the_target_it_is_named_for()
    {
        await using var application = Build(files.Load());
        await application.StartAsync(TestContext.Current.CancellationToken);

        await Until(() => log.Lines.Any(line => line.Text.Contains("accepted the registration of target audience", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_started_server_warns_about_a_certificate_that_ends_soon()
    {
        files.Serve(files.ServerAuthority.Listener(endsInDays: 29));
        await using var application = Build(files.Load());
        await application.StartAsync(TestContext.Current.CancellationToken);

        await Until(() => log.Lines.Any(line => line.Category == typeof(CertificateExpiryCheck).FullName));

        var line = Assert.Single(log.Lines, line => line.Category == typeof(CertificateExpiryCheck).FullName);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains(ServeSettings.CertificateVariable, line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_limits_are_the_ones_the_help_states()
    {
        await using var application = Build(files.Load());

        var limits = application.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits;

        Assert.Equal(
            (256, 100, 16384, 16384, (long?)null, TimeSpan.FromSeconds(130), TimeSpan.FromSeconds(30)),
            (limits.MaxConcurrentConnections,
                limits.Http2.MaxStreamsPerConnection,
                limits.MaxRequestHeadersTotalSize,
                limits.Http2.MaxRequestHeaderFieldSize,
                limits.MaxRequestBodySize,
                limits.KeepAliveTimeout,
                limits.RequestHeadersTimeout));
        var pool = new NpgsqlConnectionStringBuilder(application.Services.GetRequiredService<NpgsqlDataSource>().ConnectionString);
        Assert.Equal((true, 50, 2), (pool.Pooling, pool.MaxPoolSize, pool.Timeout));
        Assert.Equal(65536, application.Services.GetRequiredService<IOptions<GrpcServiceOptions>>().Value.MaxReceiveMessageSize);
        Assert.Equal(TimeSpan.FromSeconds(5), application.Services.GetRequiredService<IOptions<HostOptions>>().Value.ShutdownTimeout);
        Assert.Equal(TimeSpan.FromSeconds(10), PlatformTlsListener.HandshakeTimeout);
        Assert.Equal("StoppedByCaller", application.Services.GetRequiredService<IHostLifetime>().GetType().Name);
    }

    [Fact]
    public async Task A_stop_from_the_caller_ends_with_exit_code_0_after_saying_what_is_served()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var settings = files.Load();
        var error = new StringWriter();

        var running = ServeHost.RunAsync(Build(settings), settings, error, stop.Token);
        await Until(() => log.Lines.Any(line => line.Category == "Magntre.Ledger.Serve"));
        await stop.CancelAsync();

        Assert.Equal(CommandLine.Done, await running);
        var line = log.Lines.Single(line => line.Category == "Magntre.Ledger.Serve").Text;
        foreach (var phrase in new[] { "https://127.0.0.1:", "core.example:8443", "issuer", "audience", $"{settings.CertificateEnds:u}" })
        {
            Assert.Contains(phrase, line, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_server_that_stops_on_its_own_is_a_failure()
    {
        var settings = files.Load();
        var application = Build(settings);
        var lifetime = application.Services.GetRequiredService<IHostApplicationLifetime>();

        var running = ServeHost.RunAsync(application, settings, new StringWriter(), TestContext.Current.CancellationToken);
        await Until(() => log.Lines.Any(line => line.Category == "Magntre.Ledger.Serve"));
        lifetime.StopApplication();

        Assert.Equal(CommandLine.Failed, await running);
    }

    [Fact]
    public async Task A_stop_before_the_listener_opens_ends_with_exit_code_0()
    {
        var settings = files.Load();
        var error = new StringWriter();

        var code = await ServeHost.RunAsync(Build(settings), settings, error, new CancellationToken(canceled: true));

        Assert.Equal(CommandLine.Done, code);
        Assert.Equal("", error.ToString());
    }

    [Fact]
    public async Task A_port_that_is_taken_is_a_failure()
    {
        using var taken = new TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        files.Environment[ServeSettings.ListenVariable] = taken.LocalEndpoint.ToString();
        var settings = files.Load();
        var error = new StringWriter();
        var registrations = 0;
        var application = Build(settings, register: _ =>
        {
            Interlocked.Increment(ref registrations);
            return Task.FromResult<IReadOnlyList<string>>([]);
        });

        var code = await ServeHost.RunAsync(application, settings, error, TestContext.Current.CancellationToken);

        Assert.Equal(0, registrations);
        Assert.Equal(CommandLine.Failed, code);
        Assert.StartsWith("failed: the server could not listen on", error.ToString(), StringComparison.Ordinal);
    }
}
