namespace Magntre.Ledger.Server.Tests;

public sealed class CanonicalUuidTests
{
    private const string Uuid = "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f";

    [Fact]
    public void A_lower_case_UUID_is_read() => Assert.Equal(Guid.Parse(Uuid), CanonicalUuid.Read(Uuid));

    [Theory]
    [InlineData("3F2B1C4A-9D8E-4F7A-B6C5-1A2B3C4D5E6F")]
    [InlineData("3f2b1c4a9d8e4f7ab6c51a2b3c4d5e6f")]
    [InlineData("{3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f}")]
    [InlineData(" 3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("acme")]
    [InlineData("")]
    public void Anything_else_is_not(string text) => Assert.Null(CanonicalUuid.Read(text));
}
