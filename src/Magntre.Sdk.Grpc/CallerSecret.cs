using System.Diagnostics.CodeAnalysis;
using Magntre.Sdk.Tokens;

namespace Magntre.Sdk.Grpc;

public sealed class CallerSecret
{
    private const int Bytes = 32;

    private CallerSecret(string authorization) => Authorization = authorization;

    internal string Authorization { get; }

    public static bool TryParse(string text, [NotNullWhen(true)] out CallerSecret? secret)
    {
        ArgumentNullException.ThrowIfNull(text);
        var value = text.EndsWith('\n') ? text[..^1] : text;
        secret = CanonicalBase64Url.Decode(value) is { Length: Bytes } ? new($"Secret {value}") : null;
        return secret is not null;
    }
}
