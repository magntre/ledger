using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using global::Grpc.Core;

namespace Magntre.Sdk.Grpc.Tests;

public sealed class CoreKeyClientTests(StandInCore core) : IClassFixture<StandInCore>
{
    private const int LongestKeySet = (64 * 1024) - 4;

    [Fact]
    public async Task TheKeySetTheCoreServesIsReturned()
    {
        core.Answer = _ => Task.FromResult("the key set");

        Assert.Equal("the key set", await Fetch(Client()));
    }

    [Fact]
    public async Task EveryFetchOpensAConnectionOfItsOwn()
    {
        core.Answer = _ => Task.FromResult("the key set");
        var client = Client();
        var before = core.Connections;

        await Fetch(client);
        await Fetch(client);

        Assert.Equal(before + 2, core.Connections);
    }

    [Fact]
    public async Task ACoreOfAnotherAuthorityIsRefused()
    {
        var client = new CoreKeyClient("localhost", core.Port, [TestCertificate.Root().Certificate]);

        await AssertRefusedByTls(client);
    }

    [Fact]
    public async Task AHostThatTheCertificateDoesNotNameIsRefused()
    {
        var client = new CoreKeyClient("127.0.0.1", core.Port, core.Authorities);

        await AssertRefusedByTls(client);
    }

    [Theory]
    [InlineData(TlsCipherSuite.TLS_AES_256_GCM_SHA384, false)]
    [InlineData(TlsCipherSuite.TLS_AES_128_GCM_SHA256, true)]
    public async Task OnlyThePlatformsCipherSuiteCompletesAHandshake(TlsCipherSuite suite, bool refused)
    {
        var authority = TestCertificate.Root();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var fetch = Fetch(new CoreKeyClient("localhost", port, [authority.Certificate]));

        var completed = await ShakeHandsOnce(listener, fetch, authority.Listener().WithPrivateKey(), suite);

        var failure = await Assert.ThrowsAsync<RpcException>(() => fetch);
        Assert.Equal(!refused, completed);
        Assert.Equal(refused, IsRefusedByTls(failure));
    }

    [Fact]
    public async Task AnAnswerAtTheLimitIsTaken()
    {
        core.Answer = _ => Task.FromResult(new string('a', LongestKeySet));

        Assert.Equal(LongestKeySet, (await Fetch(Client())).Length);
    }

    [Fact]
    public async Task AnAnswerAboveTheLimitFails()
    {
        core.Answer = _ => Task.FromResult(new string('a', LongestKeySet + 1));

        var failure = await Assert.ThrowsAsync<RpcException>(() => Fetch(Client()));

        Assert.Equal(StatusCode.ResourceExhausted, failure.StatusCode);
    }

    [Fact]
    public async Task ARefusalByTheCoreFailsTheFetch()
    {
        core.Answer = _ => throw new RpcException(new Status(StatusCode.Unavailable, "stopping"));

        var failure = await Assert.ThrowsAsync<RpcException>(() => Fetch(Client()));

        Assert.Equal(StatusCode.Unavailable, failure.StatusCode);
    }

    [Fact]
    public async Task ACancelledFetchEndsAsCancelled()
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        core.Answer = async serving =>
        {
            asked.SetResult();
            await Task.Delay(Timeout.Infinite, serving);
            return string.Empty;
        };
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var fetch = Client().FetchAsync(cancellation.Token);
        await await Task.WhenAny(asked.Task, fetch);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetch);
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("core/elsewhere", 1)]
    [InlineData("user@core", 1)]
    [InlineData("core:5000", 1)]
    [InlineData("a b", 1)]
    [InlineData("core", 0)]
    [InlineData("core", 65536)]
    public void AnAddressThatIsNotAHostAndAPortIsRefused(string host, int port) =>
        Assert.ThrowsAny<ArgumentException>(() => new CoreKeyClient(host, port, core.Authorities));

    [Fact]
    public void TheClientsAndWhatTheyTakeAreAllThatTheProjectExports() =>
        Assert.Equal(
            [typeof(CallerSecret), typeof(CoreKeyClient), typeof(CoreRegistryClient), typeof(TargetScope)],
            typeof(CoreKeyClient).Assembly.GetExportedTypes().OrderBy(type => type.Name, StringComparer.Ordinal));

    private static Task<string> Fetch(CoreKeyClient client) => client.FetchAsync(TestContext.Current.CancellationToken);

    private static async Task AssertRefusedByTls(CoreKeyClient client) =>
        Assert.True(IsRefusedByTls(await Assert.ThrowsAsync<RpcException>(() => Fetch(client))));

    private static async Task<bool> ShakeHandsOnce(
        TcpListener listener,
        Task fetch,
        X509Certificate2 certificate,
        TlsCipherSuite suite)
    {
        var accepting = listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken).AsTask();
        await Task.WhenAny(accepting, fetch);
        if (!accepting.IsCompleted)
        {
            await fetch;
        }

        using var connection = await accepting;
        await using var stream = new SslStream(connection.GetStream());
        var options = new SslServerAuthenticationOptions
        {
            ServerCertificate = certificate,
            EnabledSslProtocols = SslProtocols.Tls13,
            CipherSuitesPolicy = new CipherSuitesPolicy([suite]),
            ApplicationProtocols = [SslApplicationProtocol.Http2],
        };
        try
        {
            await stream.AuthenticateAsServerAsync(options, TestContext.Current.CancellationToken);
            return true;
        }
        catch (AuthenticationException)
        {
            return false;
        }
    }

    private static bool IsRefusedByTls(RpcException failure)
    {
        var causes = new List<Exception>();
        for (var cause = failure.Status.DebugException; cause is not null; cause = cause.InnerException)
        {
            causes.Add(cause);
        }

        return causes.Any(cause => cause is AuthenticationException);
    }

    private CoreKeyClient Client() => new("localhost", core.Port, core.Authorities);
}
