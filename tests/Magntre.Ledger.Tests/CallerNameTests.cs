namespace Magntre.Ledger.Tests;

public class CallerNameTests
{
    public static TheoryData<string> Valid() =>
    [
        "a",
        "billing",
        "!~",
        "billing@eu+2:main",
        new string('x', CallerName.MaxLength),
        new string('x', 128),
    ];

    public static TheoryData<string> Invalid() =>
    [
        "",
        new string('x', 129),
        "a b",
        " ",
        "a\n",
        "a\u007f",
        "a\u0000b",
        "café",
    ];

    [Theory]
    [MemberData(nameof(Valid))]
    public void Constructor_VisibleAsciiWithinTheLength_KeepsTheValue(string value) =>
        Assert.Equal(value, new CallerName(value).Value);

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Constructor_EmptyTooLongOrNotVisibleAscii_Throws(string value) =>
        Assert.Throws<ArgumentException>(() => new CallerName(value));

    [Fact]
    public void Constructor_Null_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new CallerName(null!));
}
