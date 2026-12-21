namespace Magntre.Core.Persistence.Tests;

public class BalanceTotalsTests
{
    [Theory]
    [InlineData("0", 0L)]
    [InlineData("5", 5L)]
    [InlineData("4611686018427387904", 4611686018427387904L)]
    [InlineData("9223372036854775807", long.MaxValue)]
    public void ATotalThatFits_IsParsed(string digits, long expected)
    {
        Assert.True(BalanceTotals.TryParse(digits, out var total));
        Assert.Equal(expected, total);
    }

    [Theory]
    [InlineData("9223372036854775808")]
    [InlineData("9223372036854775809")]
    [InlineData("18446744073709551616")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("1.5")]
    [InlineData("1e3")]
    [InlineData("")]
    [InlineData(" 1")]
    public void ATotalThatDoesNotFitOrIsNotDigits_IsRefused(string digits) =>
        Assert.False(BalanceTotals.TryParse(digits, out _));
}
