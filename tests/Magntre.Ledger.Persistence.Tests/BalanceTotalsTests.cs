namespace Magntre.Ledger.Persistence.Tests;

public class BalanceTotalsTests
{
    public static readonly TheoryData<string, Int128> TotalsThatFit = new()
    {
        { "0", 0 },
        { "5", 5 },
        { "9223372036854775807", long.MaxValue },
        { "9223372036854775808", (Int128)long.MaxValue + 1 },
        { "170141183460469231731687303715884105727", Int128.MaxValue },
    };

    [Theory]
    [MemberData(nameof(TotalsThatFit))]
    public void ATotalThatFits_IsParsed(string digits, Int128 expected)
    {
        Assert.True(BalanceTotals.TryParse(digits, out var total));
        Assert.Equal(expected, total);
    }

    [Theory]
    [InlineData("170141183460469231731687303715884105728")]
    [InlineData("340282366920938463463374607431768211455")]
    [InlineData("1000000000000000000000000000000000000000")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("1.5")]
    [InlineData("1e3")]
    [InlineData("")]
    [InlineData(" 1")]
    public void ATotalThatDoesNotFitOrIsNotDigits_IsRefused(string digits) =>
        Assert.False(BalanceTotals.TryParse(digits, out _));
}
