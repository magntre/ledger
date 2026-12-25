namespace Magntre.Sdk.Tokens;

public closed record Verification;

public sealed record Accepted(TokenClaims Claims) : Verification;

public closed record Refused(RefusalReason Reason) : Verification;

public sealed record RefusedBeforeSignature(RefusalReason Reason) : Refused(Reason);

public sealed record RefusedAfterSignature(
    RefusalReason Reason,
    string? Subject,
    string? TokenId,
    long? IssuedAt,
    long? Expires) : Refused(Reason)
{
    public IReadOnlyList<string> Dimensions { get; init; } = [];
}
