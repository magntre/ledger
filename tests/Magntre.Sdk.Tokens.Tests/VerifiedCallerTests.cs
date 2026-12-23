using System.Buffers.Text;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Magntre.Sdk.Tokens.Tests;

public class VerifiedCallerTests
{
    private static readonly TestCertificate Root = TestCertificate.Root();
    private static readonly TestCertificate Intermediate = Root.Intermediate();
    private static readonly TestCertificate SmallerRoot = TestCertificate.Root(TestKey.MlDsa65());
    private static readonly TestCertificate ClassicalRoot = TestCertificate.Root(TestKey.Ecdsa());
    private static readonly TestCertificate SmallerIntermediate = Root.Intermediate(TestKey.MlDsa65());

    private static readonly TestCertificate UnderSmallerRoot = SmallerRoot.Intermediate();
    private static readonly TestCertificate ExpiredIntermediate = Root.Intermediate(shiftedByDays: -2);

    private static readonly TestCertificate NotAnAuthority =
        Root.Caller(new X509BasicConstraintsExtension(false, false, 0, true));

    private static readonly X509Certificate2Collection Authorities =
    [
        Root.Certificate,
        Intermediate.Certificate,
        SmallerRoot.Certificate,
        ClassicalRoot.Certificate,
        SmallerIntermediate.Certificate,
        NotAnAuthority.Certificate,
        UnderSmallerRoot.Certificate,
        ExpiredIntermediate.Certificate,
    ];

    private static readonly Dictionary<string, (TestCertificate Caller, CertificateRefusal Refusal)> Refused = new()
    {
        ["of another CA"] = (TestCertificate.Root().Caller(), CertificateRefusal.UntrustedChain),
        ["issued by a certificate that is not a CA"] = (NotAnAuthority.Caller(), CertificateRefusal.UntrustedChain),
        ["expired"] = (Root.CallerShiftedByDays(-2), CertificateRefusal.OutsideValidity),
        ["not yet valid"] = (Root.CallerShiftedByDays(2), CertificateRefusal.OutsideValidity),
        ["with a classical key"] = (Root.Caller(TestKey.Ecdsa()), CertificateRefusal.NotMlDsa87),
        ["with an ML-DSA-65 key"] = (Root.Caller(TestKey.MlDsa65()), CertificateRefusal.NotMlDsa87),
        ["under a classical root"] = (ClassicalRoot.Caller(), CertificateRefusal.NotMlDsa87),
        ["under an ML-DSA-65 root"] = (SmallerRoot.Caller(), CertificateRefusal.NotMlDsa87),
        ["under an ML-DSA-65 intermediate"] = (SmallerIntermediate.Caller(), CertificateRefusal.NotMlDsa87),
        ["under an ML-DSA-87 intermediate of an ML-DSA-65 root"] = (
            UnderSmallerRoot.Caller(), CertificateRefusal.NotMlDsa87),
        ["under an expired intermediate"] = (ExpiredIntermediate.Caller(), CertificateRefusal.OutsideValidity),
        ["that is a CA"] = (
            Root.Caller(TestCertificate.Authority(), TestCertificate.Usage(TestCertificate.Client)),
            CertificateRefusal.CertificateAuthority),
        ["for servers"] = (
            Root.Caller(TestCertificate.Usage(TestCertificate.Server)), CertificateRefusal.WrongUsage),
        ["for servers and clients"] = (
            Root.Caller(TestCertificate.Usage(TestCertificate.Client, TestCertificate.Server)),
            CertificateRefusal.WrongUsage),
        ["with no stated usage"] = (
            Root.Caller(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true)),
            CertificateRefusal.WrongUsage),
    };

    public static TheoryData<string> Names => [.. Refused.Keys];

    [Fact]
    public void ACallerUnderTheAuthorityIsNamedByItsThumbprint()
    {
        var certificate = Root.Caller().Certificate;

        var caller = VerifiedCaller.Check(certificate, [Root.Certificate], out var refusal);

        Assert.Null(refusal);
        Assert.Equal(Base64Url.EncodeToString(SHA384.HashData(certificate.RawData)), caller?.Thumbprint);
    }

    [Fact]
    public void ACallerUnderAnIntermediateOfTheAuthorityIsAccepted() =>
        Assert.NotNull(VerifiedCaller.Check(Intermediate.Caller().Certificate, Authorities, out _));

    [Theory]
    [MemberData(nameof(Names))]
    public void ACertificateThatBreaksARuleIsRefused(string name)
    {
        var (certificate, expected) = Refused[name];

        var caller = VerifiedCaller.Check(certificate.Certificate, Authorities, out var refusal);

        Assert.Null(caller);
        Assert.Equal(expected, refusal);
    }

    [Fact]
    public void AnAuthorityThatThePeerSendsIsNotTrusted()
    {
        var stranger = TestCertificate.Root();

        VerifiedCaller.Check(
            stranger.Caller().Certificate, [Root.Certificate], out var refusal, [stranger.Certificate]);

        Assert.Equal(CertificateRefusal.UntrustedChain, refusal);
    }

    [Fact]
    public void AMissingIssuerIsNotFetchedFromTheAddressTheCertificateNames()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/issuer";
        var certificate = TestCertificate.Root().Intermediate().Caller(
            TestCertificate.Usage(TestCertificate.Client),
            new X509AuthorityInformationAccessExtension([], [address])).Certificate;

        VerifiedCaller.Check(certificate, [Root.Certificate], out var refusal);

        Assert.Equal(CertificateRefusal.UntrustedChain, refusal);
        Assert.False(listener.Pending());
    }
}
