using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Magntre.Sdk.Tokens.Tests;

internal sealed record TestKey(
    X509SignatureGenerator Signing,
    HashAlgorithmName Hash,
    Func<X509Certificate2, X509Certificate2> Attach)
{
    public static TestKey MlDsa87() => MlDsa(MLDsaAlgorithm.MLDsa87);

    public static TestKey MlDsa65() => MlDsa(MLDsaAlgorithm.MLDsa65);

    public static TestKey Ecdsa()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        return new(
            X509SignatureGenerator.CreateForECDsa(key),
            HashAlgorithmName.SHA384,
            certificate => certificate.CopyWithPrivateKey(key));
    }

#pragma warning disable SYSLIB5006
    private static TestKey MlDsa(MLDsaAlgorithm algorithm)
    {
        var key = MLDsa.GenerateKey(algorithm);
        return new(
            X509SignatureGenerator.CreateForMLDsa(key),
            default,
            certificate => certificate.CopyWithPrivateKey(key));
    }
#pragma warning restore SYSLIB5006
}

internal sealed record TestCertificate(X509Certificate2 Certificate, TestKey Key)
{
    public const string Client = "1.3.6.1.5.5.7.3.2";
    public const string Server = "1.3.6.1.5.5.7.3.1";

    public static TestCertificate Root(TestKey? key = null, string? name = null) =>
        Create("root", key ?? TestKey.MlDsa87(), null, [Authority()], 0, commonName: name);

    public TestCertificate Intermediate(TestKey? key = null, int shiftedByDays = 0) =>
        Create("intermediate", key ?? TestKey.MlDsa87(), this, [Authority()], shiftedByDays);

    public TestCertificate Caller(params X509Extension[] extensions) =>
        Create("caller", TestKey.MlDsa87(), this, extensions.Length > 0 ? extensions : [Usage(Client)], 0);

    public TestCertificate Caller(TestKey key) => Create("caller", key, this, [Usage(Client)], 0);

    public TestCertificate CallerShiftedByDays(int days) =>
        Create("caller", TestKey.MlDsa87(), this, [Usage(Client)], days);

    public TestCertificate Listener(TestKey? key = null, string usage = Server, int shiftedByDays = 0, int endsInDays = 1)
    {
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        return Create("server", key ?? TestKey.MlDsa87(), this, [Usage(usage), names.Build()], shiftedByDays, endsInDays);
    }

    public X509Certificate2 WithPrivateKey() => Key.Attach(Certificate);

    public static X509BasicConstraintsExtension Authority() => new(true, false, 0, true);

    public static X509EnhancedKeyUsageExtension Usage(params string[] usages) =>
        new([.. usages.Select(usage => new Oid(usage))], false);

    private static TestCertificate Create(
        string name,
        TestKey key,
        TestCertificate? issuer,
        X509Extension[] extensions,
        int shiftedByDays,
        int endsInDays = 1,
        string? commonName = null)
    {
        var signing = issuer?.Key ?? key;
        var subject = new X500DistinguishedName($"CN={commonName ?? $"{name} {Guid.NewGuid()}"}");
        var request = new CertificateRequest(subject, key.Signing.PublicKey, signing.Hash);
        foreach (var extension in extensions)
        {
            request.CertificateExtensions.Add(extension);
        }

        var now = DateTimeOffset.UtcNow.AddDays(shiftedByDays);
        var certificate = request.Create(
            issuer?.Certificate.SubjectName ?? subject,
            signing.Signing,
            now.AddDays(issuer is null ? -100 : -1),
            now.AddDays(issuer is null ? 100 : endsInDays),
            RandomNumberGenerator.GetBytes(16));
        return new TestCertificate(certificate, key);
    }
}
