using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Magntre.Sdk.Tokens;

public sealed class KeySet
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, byte[]> keys;
    private readonly long fetchStarted;

    private KeySet(Dictionary<string, byte[]> keys, long fetchStarted)
    {
        this.keys = keys;
        this.fetchStarted = fetchStarted;
    }

    public static KeySet? Parse(string jwks, long fetchStartedTimestamp)
    {
        ArgumentNullException.ThrowIfNull(jwks);

        using var document = StrictJson.ParseObject(Encoding.UTF8.GetBytes(jwks));
        if (document is null
            || !document.RootElement.TryGetProperty("keys", out var members)
            || members.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var keys = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var member in members.EnumerateArray())
        {
            if (member.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (member.ValueKind != JsonValueKind.Object || member.TryGetProperty("priv", out _))
            {
                return null;
            }

            if (PublicKey(member) is var (id, key))
            {
                keys[id] = key;
            }
        }

        return keys.Count > 0 ? new KeySet(keys, fetchStartedTimestamp) : null;
    }

    public bool IsUsable(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);

        var age = time.GetElapsedTime(fetchStarted);
        return age >= TimeSpan.Zero && age <= MaxAge;
    }

    internal byte[]? Find(string keyId) => keys.GetValueOrDefault(keyId);

    private static (string Id, byte[] Key)? PublicKey(JsonElement member)
    {
        if (member.Text("kty") != "AKP"
            || member.Text("alg") != TokenVerifier.Algorithm
            || member.Text("pub") is not { } encoded
            || CanonicalBase64Url.Decode(encoded) is not { } key
            || key.Length != MLDsaAlgorithm.MLDsa87.PublicKeySizeInBytes)
        {
            return null;
        }

        var thumbprint = CanonicalBase64Url.Sha384(Encoding.UTF8.GetBytes(
            $$"""{"alg":"{{TokenVerifier.Algorithm}}","kty":"AKP","pub":"{{encoded}}"}"""));
        return member.Text("kid") == thumbprint ? (thumbprint, key) : null;
    }
}
