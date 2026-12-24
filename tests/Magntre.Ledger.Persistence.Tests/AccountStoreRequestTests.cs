using Microsoft.Extensions.Logging.Abstractions;

namespace Magntre.Ledger.Persistence.Tests;

public class AccountStoreRequestTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public async Task Create_WithABalanceRuleThatIsNotDefined_ThrowsBeforeAnyDatabaseWork(int rule) =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => Store().CreateAsync(new LedgerId(Guid.NewGuid()), new ExternalId("wallet"), (BalanceRule)rule, Cancel));

    [Fact]
    public void BalanceRule_HasNoZeroValue_SoAnUnsetRuleIsNeverValid() =>
        Assert.DoesNotContain(Enum.GetValues<BalanceRule>(), rule => (int)rule == 0);

    [Fact]
    public void BalanceRuleAndSide_HaveExactlyTheValuesThatTheTriggerChecks()
    {
        Assert.Equal(
            [(BalanceRule.None, 1), (BalanceRule.CreditsCoverDebits, 2), (BalanceRule.DebitsCoverCredits, 3)],
            Enum.GetValues<BalanceRule>().Select(rule => (rule, (int)rule)));
        Assert.Equal([(Side.Debit, 1), (Side.Credit, 2)], Enum.GetValues<Side>().Select(side => (side, (int)side)));
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static AccountStore Store() =>
        new(
            new LedgerDbContext(LedgerDbContext.CreateOptions("Host=unused"), new TenantId(Guid.NewGuid())),
            Callers.Plugin,
            TimeProvider.System,
            new AppendSettings(),
            NullLogger<AccountStore>.Instance);
}
