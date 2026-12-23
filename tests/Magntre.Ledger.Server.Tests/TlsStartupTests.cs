namespace Magntre.Ledger.Server.Tests;

public sealed class TlsStartupTests
{
    [Fact]
    public void A_load_that_succeeds_refuses_nothing()
    {
        Assert.Null(TlsStartup.Attempt(() => { }));
        Assert.Null(TlsStartup.Refusal);
    }

    [Fact]
    public void A_load_that_fails_is_a_refusal_with_its_causes()
    {
        var refusal = TlsStartup.Attempt(() => throw new InvalidOperationException("outer cause.", new DllNotFoundException("inner cause")));

        Assert.StartsWith("refused (environment):", refusal, StringComparison.Ordinal);
        Assert.EndsWith("outer cause. inner cause", refusal, StringComparison.Ordinal);
    }
}
