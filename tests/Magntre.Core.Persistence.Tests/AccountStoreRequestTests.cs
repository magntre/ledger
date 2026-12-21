using Microsoft.Extensions.Logging.Abstractions;

namespace Magntre.Core.Persistence.Tests;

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

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static AccountStore Store() =>
        new(
            new CoreDbContext(CoreDbContext.CreateOptions("Host=unused"), new TenantId(Guid.NewGuid())),
            TimeProvider.System,
            new AppendSettings(),
            NullLogger<AccountStore>.Instance);
}
