using System.Buffers.Text;
using System.Security.Cryptography;

namespace Magntre.Sdk.Grpc.Tests;

public sealed class CallerSecretTests
{
    private static readonly string Text = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    public void TheCanonicalTextOfThirtyTwoBytesIsTakenWithOrWithoutOneNewline(string ending)
    {
        Assert.True(CallerSecret.TryParse(Text + ending, out var secret));
        Assert.DoesNotContain(Text, secret.ToString());
    }

    public static TheoryData<string> NotSecrets => new()
    {
        string.Empty,
        "\n",
        Text + "\r\n",
        Text + "\n\n",
        Text + " ",
        " " + Text,
        Text + "=",
        Text[..^1],
        Text + "A",
        new string('A', 42),
        new string('A', 44),
        new string('A', 42) + "B",
        new string('A', 42) + "+",
    };

    [Theory]
    [MemberData(nameof(NotSecrets), DisableDiscoveryEnumeration = true)]
    public void AnyOtherTextIsRefused(string text)
    {
        Assert.False(CallerSecret.TryParse(text, out var secret));
        Assert.Null(secret);
    }
}
