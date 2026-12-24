namespace Magntre.Ledger.Tests;

public class ExternalIdTests
{
    public static TheoryData<string> Valid() =>
    [
        "a",
        "INV-2026_12.19:7/b",
        "Aa0",
        "0x" + new string('f', 64),
        "pay:0x" + new string('f', 64) + ":3",
        new string('x', ExternalId.MaxLength),
        new string('x', 128),
    ];

    public static TheoryData<string> Invalid() =>
    [
        "",
        new string('x', ExternalId.MaxLength + 1),
        new string('x', 129),
        "a b",
        "a\n",
        "\na",
        "a\nb",
        "a\tb",
        "café",
        "a\u0000b",
        "a@b",
        "a\\b",
        "a+b=",
    ];

    [Theory]
    [MemberData(nameof(Valid))]
    public void Constructor_AllowedCharactersWithinTheLength_KeepsTheValue(string value) =>
        Assert.Equal(value, new ExternalId(value).Value);

    [Theory]
    [MemberData(nameof(Valid))]
    public void TryParse_AValidKey_GivesTheSameIdAsTheConstructor(string value)
    {
        Assert.True(ExternalId.TryParse(value, out var id));
        Assert.Equal(new ExternalId(value), id);
    }

    [Theory]
    [MemberData(nameof(Invalid))]
    public void TryParse_AnInvalidKey_GivesNothing(string value)
    {
        Assert.False(ExternalId.TryParse(value, out var id));
        Assert.Null(id);
    }

    [Fact]
    public void TryParse_NoText_GivesNothing() => Assert.False(ExternalId.TryParse(null, out _));

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Constructor_EmptyTooLongOrOutsideTheAllowedCharacters_Throws(string value) =>
        Assert.Throws<ArgumentException>(() => new ExternalId(value));

    [Fact]
    public void Constructor_Null_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new ExternalId(null!));

    [Fact]
    public void Equality_ComparesBytesExactly()
    {
        Assert.Equal(new ExternalId("Inv-1"), new ExternalId("Inv-1"));
        Assert.NotEqual(new ExternalId("Inv-1"), new ExternalId("inv-1"));
    }
}
