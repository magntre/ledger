using System.Net.Security;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Magntre.Sdk.Tokens;

[SupportedOSPlatform("linux")]
public sealed class TlsClientProfile
{
    private readonly X509Certificate2Collection serverAuthorities;
    private readonly SslStreamCertificateContext? own;

    public TlsClientProfile(
        X509Certificate2Collection serverAuthorities,
        X509Certificate2? certificate = null,
        X509Certificate2Collection? intermediates = null)
    {
        PlatformTls.RequireLoaded();
        ArgumentNullException.ThrowIfNull(serverAuthorities);
        ArgumentOutOfRangeException.ThrowIfZero(serverAuthorities.Count, nameof(serverAuthorities));
        this.serverAuthorities = [.. serverAuthorities];
        own = certificate is null
            ? null
            : SslStreamCertificateContext.Create(certificate, intermediates, offline: true);
    }

    public SslClientAuthenticationOptions Options(string host)
    {
        ArgumentException.ThrowIfNullOrEmpty(host);
        return new()
        {
            TargetHost = host,
            EnabledSslProtocols = SslProtocols.Tls13,
            CipherSuitesPolicy = TlsRules.Suites,
            AllowTlsResume = false,
            ClientCertificateContext = own,
            CertificateChainPolicy = CertificateRules.TrustOnly(serverAuthorities),
            RemoteCertificateValidationCallback = (_, certificate, chain, errors) =>
                errors == SslPolicyErrors.None
                && certificate is X509Certificate2 server
                && CertificateRules.Check(
                    server,
                    serverAuthorities,
                    chain?.ChainPolicy.ExtraStore,
                    CertificateRules.ServerAuthentication) is null,
        };
    }
}
