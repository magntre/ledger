using System.Buffers.Text;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Magntre.Ledger.Persistence;

namespace Magntre.Ledger.Server.Tests;

internal sealed class ServeFiles : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();

    public ServeFiles()
    {
        Environment = new()
        {
            [SchemaLockRequest.ConnectionVariable] = "Host=db;Database=ledger;Username=magntre_server",
            [ServeSettings.ListenVariable] = "127.0.0.1:0",
            [ServeSettings.ServerCaVariable] = Certificates("server-ca.pem", ServerAuthority.Certificate),
            [ServeSettings.CallerCaVariable] = Certificates("caller-ca.pem", CallerAuthority.Certificate),
            [ServeSettings.CoreCaVariable] = Certificates("core-ca.pem", TestCertificate.Root().Certificate),
            [ServeSettings.CoreAddressVariable] = "core.example:8443",
            [ServeSettings.CoreSecretFileVariable] = Private("registrar.secret", Secret),
            [ServeSettings.CoreIssuerVariable] = "issuer",
            [ServeSettings.TargetNameVariable] = "audience",
        };
        Serve(ServerAuthority.Listener(endsInDays: 90));
    }

    public TestCertificate ServerAuthority { get; } = TestCertificate.Root();

    public TestCertificate CallerAuthority { get; } = TestCertificate.Root();

    public Dictionary<string, string?> Environment { get; }

    public string Secret { get; } = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public string Write(string name, string text)
    {
        var path = Path.Combine(folder.FullName, name);
        File.WriteAllText(path, text);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        return path;
    }

    public string Certificates(string name, params X509Certificate2[] certificates) =>
        Write(name, string.Join('\n', certificates.Select(certificate => certificate.ExportCertificatePem())));

    public void Serve(TestCertificate server, params TestCertificate[] issuers)
    {
        Environment[ServeSettings.CertificateVariable] = Certificates(
            "server.pem", [server.Certificate, .. issuers.Select(issuer => issuer.Certificate)]);
        Environment[ServeSettings.KeyVariable] = Key("server.key", server);
    }

    public string Key(string name, TestCertificate certificate)
    {
#pragma warning disable SYSLIB5006
        using var key = certificate.WithPrivateKey().GetMLDsaPrivateKey()!;
        return Private(name, key.ExportPkcs8PrivateKeyPem());
#pragma warning restore SYSLIB5006
    }

    public string Private(string name, string text)
    {
        var path = Write(name, text);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return path;
    }

    public ServeSettings Load(bool allowInsecure = false)
    {
        Assert.True(ServeSettings.TryLoad(Environment, allowInsecure, out var settings, out _, out var problem), problem);
        return settings;
    }

    public void Dispose() => folder.Delete(recursive: true);
}
