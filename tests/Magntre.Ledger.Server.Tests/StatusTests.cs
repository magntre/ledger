using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Magntre.Sdk.AspNetCore.Tests;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server.Tests;

public sealed class StatusTests : IDisposable
{
    private readonly ServeFiles files = new();

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    public void Dispose() => files.Dispose();

    private StatusRequest Request(IPEndPoint listen)
    {
        files.Environment[ServeSettings.ListenVariable] = listen.ToString();
        Assert.True(ServeSettings.TryLoadStatus(files.Environment, out var request, out var problem), problem);
        return request;
    }

    private static Task<StatusResult> AskAsync(StatusRequest request, TimeProvider? time = null, TimeSpan? deadline = null) =>
        StatusProbe.AskAsync(request, time ?? TimeProvider.System, deadline ?? Deadline, TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_running_server_with_the_certificate_of_the_file_passes_and_logs_nothing_about_it()
    {
        using var log = new CapturedLog();
        var settings = files.Load();
        await using var application = ServeHost.Build(
            settings,
            _ => Task.FromResult("""{"keys":[]}"""),
            _ => Task.FromResult<IReadOnlyList<string>>([]),
            builder => builder.AddProvider(log).SetMinimumLevel(LogLevel.Information));
        await application.StartAsync(TestContext.Current.CancellationToken);
        var port = new Uri(application.Urls.Single()).Port;

        var result = await AskAsync(Request(new(IPAddress.Loopback, port)));
        await application.StopAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Serving, result.Message);
        Assert.StartsWith("ok: 127.0.0.1:", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(log.Lines, entry => entry.Category.StartsWith("Microsoft.AspNetCore.Server", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Nothing_listening_fails()
    {
        using var closed = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        closed.Bind(new IPEndPoint(IPAddress.Loopback, 0));

        var result = await AskAsync(Request((IPEndPoint)closed.LocalEndPoint!));

        Assert.False(result.Serving);
    }

    [Fact]
    public async Task A_listener_that_never_answers_the_handshake_fails_at_the_deadline()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();

        var result = await AskAsync(Request((IPEndPoint)silent.LocalEndpoint), deadline: TimeSpan.FromMilliseconds(200));

        Assert.False(result.Serving);
        Assert.Contains("no TLS handshake", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_the_first_certificate_of_the_file_passes()
    {
        var presented = files.ServerAuthority.Listener(endsInDays: 90);
        var first = files.ServerAuthority.Listener(endsInDays: 90);
        files.Environment[ServeSettings.CertificateVariable] = files.Certificates("two.pem", first.Certificate, presented.Certificate);

        var result = await AskPresentedAsync(presented.WithPrivateKey(), TimeProvider.System);

        Assert.False(result.Serving);
        Assert.Contains("another certificate", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_first_certificate_of_a_file_with_more_passes()
    {
        var presented = files.ServerAuthority.Listener(endsInDays: 90);
        var other = files.ServerAuthority.Listener(endsInDays: 90);
        files.Environment[ServeSettings.CertificateVariable] = files.Certificates("two.pem", presented.Certificate, other.Certificate);

        var result = await AskPresentedAsync(presented.WithPrivateKey(), TimeProvider.System);

        Assert.True(result.Serving, result.Message);
    }

    [Theory]
    [InlineData(false, -1, false, "not valid before")]
    [InlineData(false, 0, true, "ok: ")]
    [InlineData(true, 0, true, "ok: ")]
    [InlineData(true, 1, false, "expired")]
    public async Task The_certificate_has_to_be_within_its_dates(bool fromItsEnd, int seconds, bool serving, string said)
    {
        var server = files.ServerAuthority.Listener(endsInDays: 90);
        files.Environment[ServeSettings.CertificateVariable] = files.Certificates("one.pem", server.Certificate);
        var edge = fromItsEnd ? server.Certificate.NotAfter : server.Certificate.NotBefore;
        var at = new DateTimeOffset(edge.ToUniversalTime()).AddSeconds(seconds);

        var result = await AskPresentedAsync(server.WithPrivateKey(), new FixedTime(at));

        Assert.Equal(serving, result.Serving);
        Assert.Contains(said, result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, CommandLine.Done)]
    [InlineData(false, CommandLine.Failed)]
    public async Task The_answer_is_written_to_the_output_of_its_outcome(bool serving, int code)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await CommandLine.RunAsync(
            ["status"],
            files.Environment,
            null,
            output,
            error,
            (_, _) => throw new InvalidOperationException("migrate must not run"),
            (_, _) => throw new InvalidOperationException("check must not run"),
            (_, _) => throw new InvalidOperationException("serve must not run"),
            (_, _) => Task.FromResult(new StatusResult(serving, "the answer")),
            TestContext.Current.CancellationToken);

        Assert.Equal(code, exit);
        Assert.Equal("the answer", (serving ? output : error).ToString().Trim());
        Assert.Empty((serving ? error : output).ToString());
    }

    [Theory]
    [InlineData("0.0.0.0:8443", "127.0.0.1:8443")]
    [InlineData("[::]:8443", "[::1]:8443")]
    [InlineData("10.1.2.3:8443", "10.1.2.3:8443")]
    public void An_unspecified_listen_address_is_asked_on_the_loopback_address(string listen, string asked) =>
        Assert.Equal(IPEndPoint.Parse(asked), StatusProbe.Local(IPEndPoint.Parse(listen)));

    [Theory]
    [InlineData(ServeSettings.ListenVariable, "")]
    [InlineData(ServeSettings.ListenVariable, "localhost:8443")]
    [InlineData(ServeSettings.CertificateVariable, "")]
    [InlineData(ServeSettings.CertificateVariable, "/no/such/file")]
    public void A_setting_it_cannot_use_is_named(string variable, string value)
    {
        files.Environment[variable] = value;

        Assert.False(ServeSettings.TryLoadStatus(files.Environment, out _, out var problem));
        Assert.Contains(variable, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_without_a_certificate_is_refused()
    {
        files.Environment[ServeSettings.CertificateVariable] = files.Write("empty.pem", "nothing");

        Assert.False(ServeSettings.TryLoadStatus(files.Environment, out _, out var problem));
        Assert.Contains("no PEM certificate", problem, StringComparison.Ordinal);
    }

    private async Task<StatusResult> AskPresentedAsync(X509Certificate2 presented, TimeProvider time)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var serving = Task.Run(
            async () =>
            {
                using var client = await listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
                await using var stream = new SslStream(client.GetStream());
                try
                {
                    await stream.AuthenticateAsServerAsync(
                        new SslServerAuthenticationOptions
                        {
                            ServerCertificate = presented,
                            ApplicationProtocols = [SslApplicationProtocol.Http2],
                        },
                        TestContext.Current.CancellationToken);
                    _ = await stream.ReadAsync(new byte[1], TestContext.Current.CancellationToken);
                }
                catch (Exception failure) when (failure is IOException or System.Security.Authentication.AuthenticationException)
                {
                }
            },
            TestContext.Current.CancellationToken);

        var result = await AskAsync(Request((IPEndPoint)listener.LocalEndpoint), time);
        await serving;
        return result;
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
