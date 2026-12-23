namespace Magntre.Sdk.Tokens;

public sealed class RegistrationException(string status, string detail, bool mayPassSoon, Exception? cause = null)
    : Exception(detail, cause)
{
    public string Status { get; } = status;

    public bool MayPassSoon { get; } = mayPassSoon;
}
