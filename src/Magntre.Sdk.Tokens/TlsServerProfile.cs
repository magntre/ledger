using System.Net.Security;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;

namespace Magntre.Sdk.Tokens;

[SupportedOSPlatform("linux")]
public sealed class TlsServerProfile
{
    private readonly SslStreamCertificateContext own;
    private readonly X509Certificate2Collection callerAuthorities;

    public TlsServerProfile(
        X509Certificate2 certificate,
        X509Certificate2Collection serverAuthorities,
        X509Certificate2Collection callerAuthorities,
        X509Certificate2Collection? intermediates = null)
    {
        PlatformTls.RequireLoaded();
        ArgumentNullException.ThrowIfNull(serverAuthorities);
        ArgumentOutOfRangeException.ThrowIfZero(serverAuthorities.Count, nameof(serverAuthorities));
        ArgumentNullException.ThrowIfNull(callerAuthorities);
        ArgumentOutOfRangeException.ThrowIfZero(callerAuthorities.Count, nameof(callerAuthorities));
        var refusal = CertificateRules.Check(
            certificate, serverAuthorities, intermediates, CertificateRules.ServerAuthentication);
        if (refusal is not null)
        {
            throw new ArgumentException($"The server certificate is refused: {refusal}.", nameof(certificate));
        }

        own = SslStreamCertificateContext.Create(certificate, intermediates, offline: true);
        this.callerAuthorities = [.. callerAuthorities];
    }

    public TlsServerConnection NewConnection() => new(own, callerAuthorities);
}
