namespace Magntre.Ledger.Tests;

public class BuildPolicyTests
{
    [Fact]
    public void LongArithmetic_OverflowThrows()
    {
        var maximum = long.MaxValue;
        var one = 1L;

        Assert.Throws<OverflowException>(() => maximum + one);
    }

    [Fact]
    public void Int128Arithmetic_OverflowThrows()
    {
        var maximum = Int128.MaxValue;
        var one = Int128.One;

        Assert.Throws<OverflowException>(() => maximum + one);
    }
}
