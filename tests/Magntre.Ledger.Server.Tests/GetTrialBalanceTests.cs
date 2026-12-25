using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server.Tests;

public sealed class GetTrialBalanceTests
{
    private static readonly AccountId Account = new(Guid.Parse("3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f"));
    private static readonly CurrencyCode Nzd = CurrencyCode.Parse("NZD");

    [Fact]
    public void A_read_is_answered_with_its_rows_as_decimal_strings()
    {
        var rows = new[] { new Persistence.TrialBalanceRow(Account, new ExternalId("billing:cash"), new CurrencyBalance(Nzd, Int128.MaxValue, 0)) };

        var response = LedgerGrpcService.Answer(new TrialBalanceRead(new TrialBalance(new(2026, 12, 1), new(2026, 12, 15), rows)));

        Assert.Equal(
            new V1.TrialBalanceRow
            {
                AccountId = "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f",
                ExternalId = "billing:cash",
                Currency = "NZD",
                Debits = "170141183460469231731687303715884105727",
                Credits = "0",
            },
            Assert.Single(response.Rows));
        Assert.Equal("2026-12-15", response.LockedThrough);
        Assert.True(response.Final);
    }

    [Theory]
    [InlineData("main", "2026-12-01", "ledger_id is not a ledger ID.")]
    [InlineData("3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f", "", "as_of is not a date.")]
    public async Task A_malformed_field_is_answered_before_anything_is_read(string ledger, string asOf, string problem)
    {
        var service = new LedgerGrpcService(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);
        var request = new GetTrialBalanceRequest { LedgerId = ledger, AsOf = asOf };

        var refused = await Assert.ThrowsAsync<RpcException>(
            () => service.GetTrialBalance(request, new FakeCall("billing", "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f")));

        Assert.Equal(StatusCode.InvalidArgument, refused.StatusCode);
        Assert.Equal(problem, refused.Status.Detail);
    }

    [Theory]
    [InlineData(StatusCode.NotFound, "NO_SUCH_LEDGER")]
    [InlineData(StatusCode.FailedPrecondition, "TOO_MANY_ROWS")]
    [InlineData(StatusCode.OutOfRange, null)]
    [InlineData(StatusCode.Aborted, null)]
    public void A_read_that_gives_no_trial_balance_has_its_status(StatusCode status, string? refusal)
    {
        TrialBalanceResult result = status switch
        {
            StatusCode.NotFound => new TrialBalanceNoSuchLedger(),
            StatusCode.FailedPrecondition => new TrialBalanceTooManyRows(1),
            StatusCode.OutOfRange => new TrialBalanceTotalTooLarge(Account, Nzd),
            _ => new TrialBalanceBusy(),
        };

        var refused = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(result));

        Assert.Equal(status, refused.StatusCode);
        Assert.Equal(refusal, refused.Trailers.GetValue("magntre-refusal"));
        var tooLarge = status == StatusCode.OutOfRange;
        Assert.Equal(tooLarge ? Account.Value.ToString() : null, refused.Trailers.GetValue("magntre-account-id"));
        Assert.Equal(tooLarge ? Nzd.Value : null, refused.Trailers.GetValue("magntre-currency"));
    }
}
