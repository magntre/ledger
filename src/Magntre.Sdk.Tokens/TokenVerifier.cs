using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Magntre.Sdk.Tokens;

public sealed class TokenVerifier
{
    internal const int MaxTokenLength = 8192;
    internal const string Algorithm = "ML-DSA-87";

    private const string Type = "magntre+jwt";
    private const string RestrictedType = "magntre-restricted+jwt";
    private const string Scheme = "Bearer ";
    private const string Thumbprint = "x5t#S384";
    private const int MaxMethods = 16;
    private const int MaxBoundLifetime = 300;
    private const int MaxUnboundLifetime = 60;
    private const long ClockSkew = 30;

    private readonly string issuer;
    private readonly string audience;
    private readonly TimeProvider time;

    public TokenVerifier(string issuer, string audience, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        this.issuer = Identity(issuer, nameof(issuer));
        this.audience = Identity(audience, nameof(audience));
        this.time = time;
    }

    internal TimeProvider Time => time;

    public Verification Verify(
        IReadOnlyList<string> authorization,
        string method,
        VerifiedCaller? caller,
        KeySet? keys)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(method);

        if (keys is null || !keys.IsUsable(time))
        {
            return Refuse(RefusalReason.KeySetUnavailable);
        }

        if (authorization.Count == 0)
        {
            return Refuse(RefusalReason.MissingToken);
        }

        if (authorization.Count != 1 || Split(authorization[0]) is not { } token)
        {
            return Refuse(RefusalReason.Malformed);
        }

        if (ReadHeader(token.Header) is not ({ } keyId, var restricted))
        {
            return Refuse(RefusalReason.Malformed);
        }

        if (keys.Find(keyId) is not { } publicKey)
        {
            return Refuse(RefusalReason.UnknownKey);
        }

        using var key = MLDsa.ImportMLDsaPublicKey(MLDsaAlgorithm.MLDsa87, publicKey);
        if (token.Signature.Length != MLDsaAlgorithm.MLDsa87.SignatureSizeInBytes
            || !key.VerifyData(token.Signed, token.Signature))
        {
            return Refuse(RefusalReason.BadSignature);
        }

        return CheckClaims(token.Body, restricted, method, caller);
    }

    private static string Identity(string value, string name) =>
        Grammar.IsIdentity(value)
            ? value
            : throw new ArgumentException("1 to 128 ASCII characters from 0x21 to 0x7E.", name);

    private static RefusedBeforeSignature Refuse(RefusalReason reason) => new(reason);

    private static CompactToken? Split(string? authorization)
    {
        if (authorization is null
            || !authorization.StartsWith(Scheme, StringComparison.Ordinal)
            || authorization.Length - Scheme.Length > MaxTokenLength)
        {
            return null;
        }

        var value = authorization[Scheme.Length..];
        var parts = value.Split('.');
        if (parts.Length != 3
            || CanonicalBase64Url.Decode(parts[0]) is not { } header
            || CanonicalBase64Url.Decode(parts[1]) is not { } body
            || CanonicalBase64Url.Decode(parts[2]) is not { } signature)
        {
            return null;
        }

        var signed = Encoding.ASCII.GetBytes(value[..(parts[0].Length + 1 + parts[1].Length)]);
        return new CompactToken(header, body, signature, signed);
    }

    private static (string KeyId, bool Restricted)? ReadHeader(byte[] header)
    {
        using var document = StrictJson.ParseObject(header);
        if (document is null)
        {
            return null;
        }

        var members = document.RootElement;
        return members.GetPropertyCount() == 3
            && members.Text("alg") == Algorithm
            && members.Text("typ") is Type or RestrictedType
            && members.Text("kid") is { Length: > 0 } keyId
                ? (keyId, members.Text("typ") == RestrictedType)
                : null;
    }

    private Verification CheckClaims(byte[] body, bool restricted, string method, VerifiedCaller? caller)
    {
        using var document = StrictJson.ParseObject(body);
        if (document is null)
        {
            return new RefusedAfterSignature(RefusalReason.Malformed, null, null, null, null);
        }

        var members = document.RootElement;
        if (ReadClaims(members) is not { } claims || ReadRestriction(members, restricted) is not { } dimensions)
        {
            return new RefusedAfterSignature(
                RefusalReason.Malformed, IdentityOf(members, "sub"), IdentityOf(members, "jti"), null, null);
        }

        if (Judge(claims, method, caller) is { } reason)
        {
            return RefuseSigned(reason, claims);
        }

        return restricted
            ? RefuseSigned(RefusalReason.RestrictionNotEnforced, claims) with { Dimensions = dimensions }
            : new Accepted(claims);
    }

    private static string[]? ReadRestriction(JsonElement members, bool restricted)
    {
        if (!members.TryGetProperty("only", out var only))
        {
            return restricted ? null : [];
        }

        return restricted ? Restrictions.Dimensions(only) : null;
    }

    private static string? IdentityOf(JsonElement claims, string name) =>
        claims.Text(name) is { } value && Grammar.IsIdentity(value) ? value : null;

    private static RefusedAfterSignature RefuseSigned(RefusalReason reason, TokenClaims claims)
    {
        var aboutTime = reason is RefusalReason.BadLifetime or RefusalReason.Expired or RefusalReason.NotYetValid;
        return new RefusedAfterSignature(
            reason,
            claims.Subject,
            claims.TokenId,
            aboutTime ? claims.IssuedAt : null,
            aboutTime ? claims.Expires : null);
    }

    private static TokenClaims? ReadClaims(JsonElement members)
    {
        if (IdentityOf(members, "iss") is not { } issuer
            || IdentityOf(members, "aud") is not { } audience
            || IdentityOf(members, "sub") is not { } subject
            || IdentityOf(members, "tenant") is not { } tenant
            || IdentityOf(members, "jti") is not { } tokenId
            || ReadMethods(members) is not { } methods
            || ReadSeconds(members, "iat") is not { } issuedAt
            || ReadSeconds(members, "exp") is not { } expires)
        {
            return null;
        }

        string? thumbprint = null;
        if (members.TryGetProperty("cnf", out var confirmation))
        {
            thumbprint = ReadThumbprint(confirmation);
            if (thumbprint is null)
            {
                return null;
            }
        }

        return new TokenClaims(issuer, audience, subject, tenant, methods, issuedAt, expires, tokenId, thumbprint);
    }

    private static string[]? ReadMethods(JsonElement members)
    {
        if (!members.TryGetProperty("methods", out var list)
            || list.ValueKind != JsonValueKind.Array
            || list.GetArrayLength() is 0 or > MaxMethods)
        {
            return null;
        }

        var methods = list.EnumerateArray()
            .Select(method => method.ValueKind == JsonValueKind.String ? method.GetString()! : string.Empty)
            .ToArray();
        return methods.All(Grammar.IsMethodPath) ? methods : null;
    }

    private static long? ReadSeconds(JsonElement members, string name) =>
        members.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt64(out var seconds)
            ? seconds
            : null;

    private static string? ReadThumbprint(JsonElement confirmation) =>
        confirmation.ValueKind == JsonValueKind.Object
        && confirmation.GetPropertyCount() == 1
        && confirmation.Text(Thumbprint) is { } value
        && CanonicalBase64Url.Decode(value) is { Length: SHA384.HashSizeInBytes }
            ? value
            : null;

    private RefusalReason? Judge(TokenClaims claims, string method, VerifiedCaller? caller)
    {
        var lifetime = (Int128)claims.Expires - claims.IssuedAt;
        var longest = claims.CertificateThumbprint is null ? MaxUnboundLifetime : MaxBoundLifetime;
        if (lifetime <= 0 || lifetime > longest)
        {
            return RefusalReason.BadLifetime;
        }

        var now = time.GetUtcNow().ToUnixTimeSeconds();
        if (now - ClockSkew > claims.Expires)
        {
            return RefusalReason.Expired;
        }

        if (claims.IssuedAt > now + ClockSkew)
        {
            return RefusalReason.NotYetValid;
        }

        if (claims.Issuer != issuer)
        {
            return RefusalReason.WrongIssuer;
        }

        if (claims.Audience != audience)
        {
            return RefusalReason.WrongAudience;
        }

        if (claims.CertificateThumbprint is { } bound && caller?.Thumbprint != bound)
        {
            return RefusalReason.BindingMismatch;
        }

        return claims.Methods.Contains(method, StringComparer.Ordinal) ? null : RefusalReason.MethodNotListed;
    }

    private sealed record CompactToken(byte[] Header, byte[] Body, byte[] Signature, byte[] Signed);
}
