namespace Magntre.Ledger.Tests;

public class MoneyTests
{
    private static readonly CurrencyCode Usd = CurrencyCode.Parse("USD");
    private static readonly CurrencyCode Nzd = CurrencyCode.Parse("NZD");

    public static readonly TheoryData<Int128> NonNegativeAmounts = new() { 0, 1, long.MaxValue, (Int128)long.MaxValue + 1, Int128.MaxValue };

    public static readonly TheoryData<Int128> NegativeAmounts = new() { -1, long.MinValue, Int128.MinValue };

    public static readonly TheoryData<Int128, Int128> SumsPastTheLargestAmount = new()
    {
        { Int128.MaxValue, 1 },
        { 1, Int128.MaxValue },
        { Int128.MaxValue, Int128.MaxValue },
    };

    [Theory]
    [MemberData(nameof(NonNegativeAmounts))]
    public void Constructor_NonNegativeAmount_KeepsAmountAndCurrency(Int128 amount)
    {
        var money = new Money(amount, Usd);

        Assert.Equal(amount, money.Amount);
        Assert.Equal(Usd, money.Currency);
    }

    [Theory]
    [MemberData(nameof(NegativeAmounts))]
    public void Constructor_NegativeAmount_Throws(Int128 amount) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Money(amount, Usd));

    [Fact]
    public void Constructor_NullCurrency_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new Money(1, null!));

    [Fact]
    public void Add_SameCurrency_SumsTheAmounts()
    {
        var total = new Money(250, Usd).Add(new Money(175, CurrencyCode.Parse("USD")));

        Assert.Equal(new Money(425, Usd), total);
    }

    [Fact]
    public void Add_ReachingTheLargestAmount_Succeeds()
    {
        var total = new Money(Int128.MaxValue - 1, Usd).Add(new Money(1, Usd));

        Assert.Equal(Int128.MaxValue, total.Amount);
    }

    [Fact]
    public void Add_PastTheLargestLong_DoesNotWrap()
    {
        var total = new Money(long.MaxValue, Usd).Add(new Money(long.MaxValue, Usd));

        Assert.Equal((Int128)long.MaxValue * 2, total.Amount);
    }

    [Theory]
    [MemberData(nameof(SumsPastTheLargestAmount))]
    public void Add_PastTheLargestAmount_Throws(Int128 first, Int128 second)
    {
        var left = new Money(first, Usd);
        var right = new Money(second, Usd);

        Assert.Throws<OverflowException>(() => left.Add(right));
    }

    [Fact]
    public void Add_DifferentCurrencies_Throws()
    {
        var dollars = new Money(100, Usd);
        var kiwiDollars = new Money(100, Nzd);

        Assert.Throws<InvalidOperationException>(() => dollars.Add(kiwiDollars));
    }

    [Fact]
    public void Add_Null_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new Money(1, Usd).Add(null!));

    [Fact]
    public void Equality_IsByAmountAndCurrency()
    {
        Assert.Equal(new Money(100, Usd), new Money(100, Usd));
        Assert.Equal(new Money(100, Usd).GetHashCode(), new Money(100, Usd).GetHashCode());
        Assert.NotEqual(new Money(100, Usd), new Money(101, Usd));
        Assert.NotEqual(new Money(100, Usd), new Money(100, Nzd));
    }
}
