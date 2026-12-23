namespace Magntre.Sdk.Tokens;

public sealed record TokenClaims(
    string Issuer,
    string Audience,
    string Subject,
    string Tenant,
    IReadOnlyList<string> Methods,
    long IssuedAt,
    long Expires,
    string TokenId,
    string? CertificateThumbprint);
