using System.Text.Json;

namespace Magntre.Sdk.Tokens;

public enum RefusalReason
{
    KeySetUnavailable,
    MissingToken,
    Malformed,
    UnknownKey,
    BadSignature,
    BadLifetime,
    Expired,
    NotYetValid,
    WrongIssuer,
    WrongAudience,
    BindingMismatch,
    MethodNotListed,
    RestrictionNotEnforced,
}

public static class RefusalReasonNames
{
    public static string Name(this RefusalReason reason) =>
        JsonNamingPolicy.SnakeCaseUpper.ConvertName(reason.ToString());
}
