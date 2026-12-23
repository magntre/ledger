using System.Security.Cryptography.X509Certificates;

namespace Magntre.Sdk.Tls.Tests;

internal static class Pki
{
    public static readonly TestCertificate ServerCa = TestCertificate.Root();
    public static readonly TestCertificate CallerCa = TestCertificate.Root();

    public static readonly TestCertificate Server = ServerCa.Listener();
    public static readonly TestCertificate Caller = CallerCa.Caller();

    public static TlsClientProfile Client(TestCertificate? caller = null, X509Certificate2Collection? intermediates = null) =>
        new([ServerCa.Certificate], caller?.WithPrivateKey(), intermediates);

    public static TlsServerProfile Listener() =>
        new(Server.WithPrivateKey(), [ServerCa.Certificate], [CallerCa.Certificate]);
}
