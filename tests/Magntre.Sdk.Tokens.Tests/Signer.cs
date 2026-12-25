using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Magntre.Sdk.Tokens.Tests;

internal sealed class Signer : IDisposable
{
    public const string Method = "/test.Service/Call";

    private readonly MLDsa key = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa87);
    private readonly string publicKey;

    public Signer()
    {
        publicKey = Base64Url.EncodeToString(key.ExportMLDsaPublicKey());
        KeyId = Base64Url.EncodeToString(SHA384.HashData(Encoding.UTF8.GetBytes(
            $$"""{"alg":"ML-DSA-87","kty":"AKP","pub":"{{publicKey}}"}""")));
    }

    public string KeyId { get; }

    public string Jwk => $$"""{"alg":"ML-DSA-87","kty":"AKP","pub":"{{publicKey}}","kid":"{{KeyId}}"}""";

    public KeySet KeySet(TimeProvider time) =>
        Tokens.KeySet.Parse($$"""{"keys":[{{Jwk}}]}""", time.GetTimestamp())!;

    public string Authorization(string claims, string type = "magntre+jwt")
    {
        var header = $$"""{"alg":"ML-DSA-87","kid":"{{KeyId}}","typ":"{{type}}"}""";
        var signed = $"{Encode(header)}.{Encode(claims)}";
        return $"Bearer {signed}.{Base64Url.EncodeToString(key.SignData(Encoding.ASCII.GetBytes(signed)))}";
    }

    public static string Claims(
        long issuedAt, long expires, string extra = "", string tenant = "tenant", string method = Method) =>
        $$"""{"iss":"issuer","aud":"audience","sub":"caller","tenant":"{{tenant}}","methods":["{{method}}"],"iat":{{issuedAt}},"exp":{{expires}},"jti":"id"{{extra}}}""";

    public void Dispose() => key.Dispose();

    private static string Encode(string json) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(json));
}
