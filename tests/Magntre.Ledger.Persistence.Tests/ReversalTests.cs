namespace Magntre.Ledger.Persistence.Tests;

public class ReversalTests
{
    private static readonly CurrencyCode Usd = CurrencyCode.Parse("USD");
    private static readonly CurrencyCode Eur = CurrencyCode.Parse("EUR");
    private static readonly AccountId A = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly AccountId B = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    private static readonly EntryLine[] Reversed = [Line(A, 5, Side.Debit), Line(A, 5, Side.Debit), Line(B, 10, Side.Credit)];

    private static readonly Dictionary<string, EntryLine[]> NotMirrors = new()
    {
        ["the same sides"] = Reversed,
        ["another account"] = [Line(B, 5, Side.Credit), Line(A, 5, Side.Credit), Line(B, 10, Side.Debit)],
        ["another amount"] = [Line(A, 4, Side.Credit), Line(A, 6, Side.Credit), Line(B, 10, Side.Debit)],
        ["another currency"] = [Line(A, 5, Side.Credit, Eur), Line(A, 5, Side.Credit), Line(B, 10, Side.Debit)],
        ["two lines as one"] = [Line(A, 10, Side.Credit), Line(B, 10, Side.Debit)],
        ["one line twice instead of another"] = [Line(A, 5, Side.Credit), Line(B, 10, Side.Debit), Line(B, 10, Side.Debit)],
    };

    public static TheoryData<string> NotMirrorNames => new(NotMirrors.Keys);

    [Fact]
    public void SwappedSides_InAnyOrder_Mirror() =>
        Assert.True(Reversal.Mirrors([Line(B, 10, Side.Debit), Line(A, 5, Side.Credit), Line(A, 5, Side.Credit)], Reversed));

    [Theory]
    [MemberData(nameof(NotMirrorNames))]
    public void AnythingElse_DoesNotMirror(string name) =>
        Assert.False(Reversal.Mirrors(NotMirrors[name], Reversed));

    private static EntryLine Line(AccountId account, long amount, Side side, CurrencyCode? currency = null) =>
        new(account, new Money(amount, currency ?? Usd), side);
}
