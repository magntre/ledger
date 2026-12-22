namespace Magntre.Ledger.Tests;

public class EntryIdTests
{
    [Fact]
    public void Constructor_AnyNonEmptyGuid_KeepsTheValue()
    {
        var value = Guid.NewGuid();

        Assert.Equal(value, new EntryId(value).Value);
    }

    [Fact]
    public void Constructor_EmptyGuid_Throws() =>
        Assert.Throws<ArgumentException>(() => new EntryId(Guid.Empty));

    [Fact]
    public void Equality_IsByValue()
    {
        var value = Guid.NewGuid();

        Assert.Equal(new EntryId(value), new EntryId(value));
        Assert.NotEqual(new EntryId(value), new EntryId(Guid.NewGuid()));
    }
}
