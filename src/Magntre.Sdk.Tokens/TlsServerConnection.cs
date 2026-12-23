using System.Net.Security;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Magntre.Sdk.Tokens;

[SupportedOSPlatform("linux")]
public sealed class TlsServerConnection
{
    internal TlsServerConnection(SslStreamCertificateContext own, X509Certificate2Collection callerAuthorities)
    {
        var handshakes = 0;
        Options = new()
        {
            EnabledSslProtocols = SslProtocols.Tls13,
            CipherSuitesPolicy = TlsRules.Suites,
            AllowTlsResume = false,
            ServerCertificateContext = own,
            ClientCertificateRequired = true,
            CertificateChainPolicy = CertificateRules.TrustOnly(callerAuthorities),
            RemoteCertificateValidationCallback = (_, certificate, chain, _) =>
            {
                if (Interlocked.Increment(ref handshakes) > 1)
                {
                    return false;
                }

                if (certificate is null)
                {
                    return true;
                }

                Caller = VerifiedCaller.Check(
                    (X509Certificate2)certificate, callerAuthorities, out _, chain?.ChainPolicy.ExtraStore);
                return Caller is not null;
            },
        };
    }

    public SslServerAuthenticationOptions Options { get; }

    public VerifiedCaller? Caller { get; private set; }
}
