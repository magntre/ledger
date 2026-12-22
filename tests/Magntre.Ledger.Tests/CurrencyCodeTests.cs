namespace Magntre.Ledger.Tests;

public class CurrencyCodeTests
{
    [Theory]
    [InlineData("USD")]
    [InlineData("NZD")]
    [InlineData("A")]
    [InlineData("TOKN")]
    [InlineData("TOKEN")]
    [InlineData("TOKN.NET1")]
    [InlineData("TOKN-NET2")]
    [InlineData("X_1")]
    [InlineData("A1")]
    [InlineData("A.B-C_1")]
    [InlineData("TOKN1.NET2-X")]
    [InlineData("ABCDEFGHIJKLMNOP")]
    public void Parse_ValidCode_KeepsTheText(string text)
    {
        var code = CurrencyCode.Parse(text);

        Assert.Equal(text, code.Value);
        Assert.Equal(text, code.ToString());
    }

    [Theory]
    [InlineData("usd")]
    [InlineData("Tokn")]
    public void Parse_Lowercase_IsRejectedAndNotFixed(string text) =>
        Assert.Throws<FormatException>(() => CurrencyCode.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("ABCDEFGHIJKLMNOPQ")]
    [InlineData(" USD")]
    [InlineData("USD ")]
    [InlineData("USD\n")]
    public void Parse_WrongLengthOrPadding_IsRejected(string text) =>
        Assert.Throws<FormatException>(() => CurrencyCode.Parse(text));

    [Theory]
    [InlineData("1USD")]
    [InlineData(".USD")]
    [InlineData("USD.")]
    [InlineData("USD..X")]
    [InlineData("USD.-X")]
    [InlineData("US D")]
    [InlineData("U$D")]
    [InlineData("USD@X")]
    [InlineData("USD/X")]
    [InlineData("\u00DCSD")]
    [InlineData("\uFF35SD")]
    public void Parse_OutsideTheAllowedCharactersOrOrder_IsRejected(string text) =>
        Assert.Throws<FormatException>(() => CurrencyCode.Parse(text));

    [Fact]
    public void Parse_Null_Throws() =>
        Assert.Throws<ArgumentNullException>(() => CurrencyCode.Parse((string)null!));

    [Fact]
    public void Parse_InvalidInput_DoesNotEchoItInTheMessage()
    {
        var error = Assert.Throws<FormatException>(() => CurrencyCode.Parse("secret-input"));

        Assert.DoesNotContain("secret", error.Message);
    }

    [Fact]
    public void TryParse_ValidCode_ReturnsTheCode()
    {
        Assert.True(CurrencyCode.TryParse("NZD", out var code));
        Assert.Equal("NZD", code.Value);
    }

    [Fact]
    public void TryParse_InvalidOrNull_ReturnsFalseAndNoCode()
    {
        Assert.False(CurrencyCode.TryParse("nzd", out var lowercase));
        Assert.Null(lowercase);

        Assert.False(CurrencyCode.TryParse(null, out var missing));
        Assert.Null(missing);
    }

    [Fact]
    public void SpanParsing_BehavesLikeStringParsing()
    {
        Assert.Equal(CurrencyCode.Parse("USD"), CurrencyCode.Parse("USD".AsSpan(), null));
        Assert.False(CurrencyCode.TryParse("usd".AsSpan(), null, out _));
    }

    [Fact]
    public void ParsingThroughTheInterface_BehavesLikeTheTypeItself()
    {
        Assert.Equal(CurrencyCode.Parse("USD"), ParseWith<CurrencyCode>("USD"));
        Assert.Throws<FormatException>(() => ParseWith<CurrencyCode>("usd"));
    }

    [Fact]
    public void FormatProvider_IsIgnored()
    {
        var provider = new ThrowingProvider();

        Assert.Equal("USD", CurrencyCode.Parse("USD", provider).Value);
        Assert.False(CurrencyCode.TryParse("usd", provider, out _));
    }

    [Fact]
    public void Equality_IsByText()
    {
        var first = CurrencyCode.Parse("USD");
        var second = CurrencyCode.Parse("USD");

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, CurrencyCode.Parse("NZD"));
    }

    private static T ParseWith<T>(string text) where T : IParsable<T> => T.Parse(text, null);

    private sealed class ThrowingProvider : IFormatProvider
    {
        public object? GetFormat(Type? formatType) =>
            throw new InvalidOperationException("The format provider must not be used.");
    }
}
