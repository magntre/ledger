using System.Buffers.Text;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;

namespace Magntre.Sdk.Tls.Tests;

public class CertificateTests
{
    private static readonly Dictionary<string, TestCertificate> RefusedCallers = new()
    {
        ["of the CA of server certificates"] = Pki.ServerCa.Caller(),
        ["for servers"] = Pki.CallerCa.Caller(TestCertificate.Usage(TestCertificate.Server)),
        ["that has expired"] = Pki.CallerCa.CallerShiftedByDays(-2),
    };

    private static readonly Dictionary<string, TestCertificate> RefusedServers = new()
    {
        ["of the CA of caller certificates"] = Pki.CallerCa.Listener(),
        ["for clients"] = Pki.ServerCa.Listener(usage: TestCertificate.Client),
        ["with an ML-DSA-65 key"] = Pki.ServerCa.Listener(TestKey.MlDsa65()),
        ["with a classical key"] = Pki.ServerCa.Listener(TestKey.Ecdsa()),
        ["that has expired"] = Pki.ServerCa.Listener(shiftedByDays: -2),
    };

    public static TheoryData<string> CallerNames => [.. RefusedCallers.Keys];

    public static TheoryData<string> ServerNames => [.. RefusedServers.Keys];

    [Fact]
    public async Task ACallerWithoutACertificateIsAcceptedAsNobody()
    {
        var connection = Pki.Listener().NewConnection();

        var failures = await Handshake.RunAsync(connection.Options, Pki.Client().Options("localhost"));

        Assert.Equal((null, null), failures);
        Assert.Null(connection.Caller);
    }

    [Fact]
    public async Task ACallerWithACertificateIsNamedByIt()
    {
        var connection = Pki.Listener().NewConnection();

        var failures = await Handshake.RunAsync(connection.Options, Pki.Client(Pki.Caller).Options("localhost"));

        Assert.Equal((null, null), failures);
        Assert.Equal(
            Base64Url.EncodeToString(SHA384.HashData(Pki.Caller.Certificate.RawData)),
            connection.Caller?.Thumbprint);
    }

    [Fact]
    public async Task AConnectionServesOneHandshakeOnly()
    {
        var connection = Pki.Listener().NewConnection();
        await Handshake.RunAsync(connection.Options, Pki.Client(Pki.Caller).Options("localhost"));

        var (server, _) = await Handshake.RunAsync(connection.Options, Pki.Client().Options("localhost"));

        Assert.IsType<AuthenticationException>(server);
    }

    [Fact]
    public async Task IntermediatesThatEachSideSendsAreUsed()
    {
        var serverIssuer = Pki.ServerCa.Intermediate();
        var callerIssuer = Pki.CallerCa.Intermediate();
        var connection = new TlsServerProfile(
            serverIssuer.Listener().WithPrivateKey(),
            [Pki.ServerCa.Certificate],
            [Pki.CallerCa.Certificate],
            [serverIssuer.Certificate]).NewConnection();
        var client = Pki.Client(callerIssuer.Caller(), [callerIssuer.Certificate]);

        var failures = await Handshake.RunAsync(connection.Options, client.Options("localhost"));

        Assert.Equal((null, null), failures);
        Assert.NotNull(connection.Caller);
    }

    [Theory]
    [MemberData(nameof(CallerNames))]
    public async Task ACallerCertificateThatBreaksARuleEndsTheHandshake(string name)
    {
        var connection = Pki.Listener().NewConnection();

        var (server, _) = await Handshake.RunAsync(
            connection.Options, Pki.Client(RefusedCallers[name]).Options("localhost"));

        Assert.IsType<AuthenticationException>(server);
        Assert.Null(connection.Caller);
    }

    [Theory]
    [MemberData(nameof(ServerNames))]
    public async Task AServerCertificateThatBreaksARuleIsRefused(string name)
    {
        var client = await ConnectToBareServerAsync(RefusedServers[name]);

        Assert.IsType<AuthenticationException>(client);
    }

    [Fact]
    public async Task ABareServerThatKeepsEveryRuleIsAccepted() =>
        Assert.Null(await ConnectToBareServerAsync(Pki.Server));

    [Fact]
    public async Task AServerCertificateForAnotherHostIsRefused()
    {
        var (_, client) = await Handshake.RunAsync(
            Pki.Listener().NewConnection().Options, Pki.Client().Options("elsewhere"));

        Assert.IsType<AuthenticationException>(client);
    }

    [Fact]
    public void AListenerDoesNotStartWithACertificateItsCallersWouldRefuse() =>
        Assert.Throws<ArgumentException>(() => new TlsServerProfile(
            Pki.CallerCa.Listener().WithPrivateKey(), [Pki.ServerCa.Certificate], [Pki.CallerCa.Certificate]));

    [Fact]
    public void NeitherSideAllowsResumptionOrAnOlderProtocol()
    {
        var client = Pki.Client().Options("localhost");
        var server = Pki.Listener().NewConnection().Options;

        Assert.Equal((false, SslProtocols.Tls13), (client.AllowTlsResume, client.EnabledSslProtocols));
        Assert.Equal((false, SslProtocols.Tls13), (server.AllowTlsResume, server.EnabledSslProtocols));
    }

    [Fact]
    public void DatesAreJudgedByTheCurrentTimeNotTheTimeTheOptionsWereMade()
    {
        Assert.True(Pki.Client().Options("localhost").CertificateChainPolicy?.VerificationTimeIgnored);
        Assert.True(Pki.Listener().NewConnection().Options.CertificateChainPolicy?.VerificationTimeIgnored);
    }

    [Fact]
    public void NoProfileIsMadeWithoutAnAuthorityForThePeer()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TlsClientProfile([]));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new TlsServerProfile(Pki.Server.WithPrivateKey(), [Pki.ServerCa.Certificate], []));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new TlsServerProfile(Pki.Server.WithPrivateKey(), [], [Pki.CallerCa.Certificate]));
    }

    [Fact]
    public void LoadingAgainChangesNothing()
    {
        PlatformTls.Load();

        TlsRules.RequireGroup();
    }

    [Fact]
    public void ASettingThatCannotBeReadIsAnError() =>
        Assert.Contains(
            "NCONF_load_bio",
            Assert.Throws<InvalidOperationException>(
                () => OpenSslConfiguration.Apply("openssl_conf = init\n[init\n")).Message,
            StringComparison.Ordinal);

    private static async Task<Exception?> ConnectToBareServerAsync(TestCertificate certificate)
    {
        var server = new SslServerAuthenticationOptions
        {
            ServerCertificateContext = SslStreamCertificateContext.Create(
                certificate.WithPrivateKey(), null, offline: true),
        };

        var (_, client) = await Handshake.RunAsync(server, Pki.Client().Options("localhost"));

        return client;
    }
}
