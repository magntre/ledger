namespace Magntre.Sdk.Tokens;

public closed record RegistrationEvent;

public sealed record Registered : RegistrationEvent;

public sealed record RegistrationFailed(string? Status, string Detail, DateTimeOffset? LastSuccess) : RegistrationEvent;

public sealed record IgnoredScopesChanged(IReadOnlyList<string> Scopes) : RegistrationEvent;
