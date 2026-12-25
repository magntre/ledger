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
        var options = Restricted(serverAuthorities);
        options.TargetHost = host;
        options.ClientCertificateContext = own;
        options.RemoteCertificateValidationCallback = (_, certificate, chain, errors) =>
            errors == SslPolicyErrors.None
            && certificate is X509Certificate2 server
            && CertificateRules.Check(
                server,
                serverAuthorities,
                chain?.ChainPolicy.ExtraStore,
                CertificateRules.ServerAuthentication) is null;
        return options;
    }

    public static SslClientAuthenticationOptions Exactly(X509Certificate2 server, Action refused)
    {
        PlatformTls.RequireLoaded();
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(refused);
        var options = Restricted([server]);
        options.ApplicationProtocols = [SslApplicationProtocol.Http2];
        options.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
        {
            var same = certificate is X509Certificate2 presented
                && presented.RawDataMemory.Span.SequenceEqual(server.RawDataMemory.Span);
            if (!same)
            {
                refused();
            }

            return same;
        };
        return options;
    }

    private static SslClientAuthenticationOptions Restricted(X509Certificate2Collection trusted) => new()
    {
        EnabledSslProtocols = SslProtocols.Tls13,
        CipherSuitesPolicy = TlsRules.Suites,
        AllowTlsResume = false,
        CertificateChainPolicy = CertificateRules.TrustOnly(trusted),
    };
}
