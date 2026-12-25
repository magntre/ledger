using System.Reflection;

namespace Magntre.Ledger.Persistence.Tests;

public class EntryContentTests
{
    private static readonly CurrencyCode Usd = CurrencyCode.Parse("USD");
    private static readonly CurrencyCode Eur = CurrencyCode.Parse("EUR");
    private static readonly AccountId A = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly AccountId B = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly DateOnly Posted = new(2026, 12, 18);

    private static readonly Dictionary<string, (string Property, EntryContent Variant)> Changes = new()
    {
        ["another posting date"] = ("EntryContent.PostingDate", Content(Posted.AddDays(1), Debit(), Credit())),
        ["lines in another order"] = ("EntryContent.Lines", Content(Posted, Credit(), Debit())),
        ["more lines"] = ("EntryContent.Lines", Content(Posted, Debit(), Credit(), Credit(), Debit())),
        ["another account"] = ("EntryLine.Account", Content(Posted, Debit(B), Credit())),
        ["another amount"] = ("Money.Amount", Content(Posted, Debit(amount: 6), Credit())),
        ["another currency"] = ("Money.Currency", Content(Posted, Debit(currency: Eur), Credit())),
        ["another side"] = ("EntryLine.Side", Content(Posted, Credit(A), Credit())),
        ["a reversed entry"] = ("EntryContent.Reverses", Content(Posted, Debit(), Credit()) with { Reverses = new EntryId(A.Value) }),
    };

    public static TheoryData<string> ChangeNames => new(Changes.Keys);

    [Fact]
    public void SameDateAndLines_AreEqualAndHashAlike()
    {
        var same = Content(Posted, Debit(), Credit());

        Assert.Equal(Original(), same);
        Assert.Equal(Original().GetHashCode(), same.GetHashCode());
    }

    [Theory]
    [MemberData(nameof(ChangeNames))]
    public void OneChange_IsNotEqual(string change)
    {
        Assert.NotEqual(Original(), Changes[change].Variant);
    }

    [Fact]
    public void EveryPropertyOfTheComparedTypes_HasAChange()
    {
        var properties = new[] { typeof(EntryContent), typeof(EntryLine), typeof(Money) }
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.Name != "EqualityContract")
                .Select(property => $"{type.Name}.{property.Name}"))
            .Where(name => name != "EntryLine.Money")
            .Order();

        Assert.Equal(properties, Changes.Values.Select(change => change.Property).Distinct().Order());
    }

    private static EntryLine Debit(AccountId? account = null, long amount = 5, CurrencyCode? currency = null) =>
        new(account ?? A, new Money(amount, currency ?? Usd), Side.Debit);

    private static EntryLine Credit(AccountId? account = null, long amount = 5, CurrencyCode? currency = null) =>
        new(account ?? B, new Money(amount, currency ?? Usd), Side.Credit);

    private static EntryContent Content(DateOnly date, params EntryLine[] lines) => new(date, [.. lines], null);

    private static EntryContent Original() => Content(Posted, Debit(), Credit());
}
