using Google.Protobuf.Reflection;
using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server.Tests;

public sealed class GetBalanceTests
{
    private const string Id = "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f";

    [Fact]
    public void A_balance_is_answered_in_decimal_strings_with_the_lock_and_whether_it_is_final()
    {
        var balance = new AccountBalance(
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 15),
            [new CurrencyBalance(CurrencyCode.Parse("NZD"), Int128.MaxValue, 0)]);

        var response = LedgerGrpcService.Answer(new BalanceRead(balance));

        Assert.Equal("2026-12-15", response.LockedThrough);
        Assert.True(response.Final);
        Assert.Equal(
            new CurrencyTotals { Currency = "NZD", Debits = "170141183460469231731687303715884105727", Credits = "0" },
            Assert.Single(response.Totals));
    }

    [Fact]
    public void A_balance_of_a_ledger_with_no_lock_has_no_locked_date_and_is_not_final()
    {
        var response = LedgerGrpcService.Answer(new BalanceRead(new AccountBalance(new DateOnly(2026, 12, 1), null, [])));

        Assert.Equal(string.Empty, response.LockedThrough);
        Assert.False(response.Final);
        Assert.Empty(response.Totals);
    }

    public static TheoryData<BalanceResult, StatusCode, string?, string?> Refusals => new()
    {
        { new BalanceNoSuchLedger(), StatusCode.NotFound, "NO_SUCH_LEDGER", null },
        { new BalanceNoSuchAccount(), StatusCode.NotFound, "NO_SUCH_ACCOUNT", null },
        { new BalanceTotalTooLarge(CurrencyCode.Parse("NZD")), StatusCode.OutOfRange, null, "NZD" },
        { new BalanceBusy(), StatusCode.Aborted, null, null },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void A_balance_that_is_not_read_has_a_status(BalanceResult result, StatusCode status, string? refusal, string? currency)
    {
        var refused = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(result));

        Assert.Equal(status, refused.StatusCode);
        Assert.Equal(refusal, refused.Trailers.GetValue("magntre-refusal"));
        Assert.Equal(currency, refused.Trailers.GetValue("magntre-currency"));
    }

    [Theory]
    [InlineData("main", Id, "2026-12-01", "ledger_id is not a ledger ID.")]
    [InlineData(Id, "main", "2026-12-01", "account_id is not an account ID.")]
    [InlineData(Id, Id, "", "as_of is not a date.")]
    public async Task A_malformed_field_is_answered_before_anything_is_read(string ledger, string account, string asOf, string problem)
    {
        var service = new LedgerGrpcService(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);
        var request = new GetBalanceRequest { LedgerId = ledger, AccountId = account, AsOf = asOf };

        var refused = await Assert.ThrowsAsync<RpcException>(() => service.GetBalance(request, new FakeCall("billing", Id)));

        Assert.Equal(StatusCode.InvalidArgument, refused.StatusCode);
        Assert.Equal(problem, refused.Status.Detail);
    }

    [Fact]
    public void No_field_of_the_contract_is_a_floating_point_number() =>
        Assert.DoesNotContain(
            V1.LedgerService.Descriptor.File.MessageTypes.SelectMany(message => message.Fields.InDeclarationOrder()),
            field => field.FieldType is FieldType.Float or FieldType.Double);
}
