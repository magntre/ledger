using System.Security.Cryptography.X509Certificates;

namespace Magntre.Sdk.Tokens;

internal static class CertificateRules
{
    public const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";
    public const string ClientAuthentication = "1.3.6.1.5.5.7.3.2";

    private const string MlDsa87 = "2.16.840.1.101.3.4.3.19";

    public static X509ChainPolicy TrustOnly(X509Certificate2Collection authorities)
    {
        var policy = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            RevocationMode = X509RevocationMode.NoCheck,
            DisableCertificateDownloads = true,
        };
        policy.CustomTrustStore.AddRange(authorities);
        return policy;
    }

    public static CertificateRefusal? Check(
        X509Certificate2 certificate,
        X509Certificate2Collection authorities,
        X509Certificate2Collection? intermediates,
        string usage)
    {
        using var chain = new X509Chain { ChainPolicy = TrustOnly(authorities) };
        chain.ChainPolicy.ExtraStore.AddRange(intermediates ?? []);
        return chain.Build(certificate) ? Judge(chain, usage) : WhyNotBuilt(chain);
    }

    private static CertificateRefusal WhyNotBuilt(X509Chain chain) =>
        chain.ChainStatus.All(status => status.Status == X509ChainStatusFlags.NotTimeValid)
            ? CertificateRefusal.OutsideValidity
            : CertificateRefusal.UntrustedChain;

    private static CertificateRefusal? Judge(X509Chain chain, string usage)
    {
        if (!chain.ChainElements.All(element => IsMlDsa87(element.Certificate)))
        {
            return CertificateRefusal.NotMlDsa87;
        }

        var extensions = chain.ChainElements[0].Certificate.Extensions;
        if (extensions.OfType<X509BasicConstraintsExtension>().Any(constraints => constraints.CertificateAuthority))
        {
            return CertificateRefusal.CertificateAuthority;
        }

        return extensions.OfType<X509EnhancedKeyUsageExtension>().ToArray()
            is [{ EnhancedKeyUsages: [var only] }] && only.Value == usage
                ? null
                : CertificateRefusal.WrongUsage;
    }

    private static bool IsMlDsa87(X509Certificate2 certificate) =>
        certificate.PublicKey.Oid.Value == MlDsa87 && certificate.SignatureAlgorithm.Value == MlDsa87;
}
