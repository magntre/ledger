using System.Security.Cryptography.X509Certificates;

namespace Magntre.Sdk.Tokens;

public sealed class VerifiedCaller
{
    private VerifiedCaller(string thumbprint) => Thumbprint = thumbprint;

    public string Thumbprint { get; }

    internal static VerifiedCaller? Check(
        X509Certificate2 certificate,
        X509Certificate2Collection authorities,
        out CertificateRefusal? refusal,
        X509Certificate2Collection? intermediates = null)
    {
        refusal = CertificateRules.Check(
            certificate, authorities, intermediates, CertificateRules.ClientAuthentication);
        return refusal is null
            ? new VerifiedCaller(CanonicalBase64Url.Sha384(certificate.RawDataMemory.Span))
            : null;
    }
}
