using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server.Tests;

public sealed class GetEntryTests
{
    private const string Ledger = "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f";

    [Fact]
    public void An_entry_is_answered_with_its_lines_in_their_order()
    {
        var entry = Guid.Parse("11111111-2222-4333-8444-555555555555");
        var account = Guid.Parse("22222222-3333-4444-8555-666666666666");
        var money = new Money(Int128.MaxValue, CurrencyCode.Parse("EUR"));

        var response = LedgerGrpcService.Answer(new EntryFound(new ReadEntry(
            new EntryId(entry),
            new ExternalId("billing:invoice-1"),
            new DateOnly(2026, 12, 3),
            [
                new(new AccountId(account), money, Magntre.Ledger.Side.Debit),
                new(new AccountId(entry), money, Magntre.Ledger.Side.Credit),
            ])));

        Assert.Equal(
            (entry.ToString(), "billing:invoice-1", "2026-12-03"),
            (response.EntryId, response.ExternalId, response.PostingDate));
        Assert.Equal(
            [(account.ToString(), V1.Side.Debit), (entry.ToString(), V1.Side.Credit)],
            response.Lines.Select(line => (line.AccountId, line.Side)));
        Assert.All(response.Lines, line => Assert.Equal(("170141183460469231731687303715884105727", "EUR"), (line.Amount, line.Currency)));
    }

    [Theory]
    [InlineData("main", Ledger, "ledger_id is not a ledger ID.")]
    [InlineData(Ledger, "first", "entry_id is not an entry ID.")]
    public async Task A_malformed_field_is_answered_before_anything_is_read(string ledger, string entry, string problem)
    {
        var service = new LedgerGrpcService(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);
        var request = new GetEntryRequest { LedgerId = ledger, EntryId = entry };

        var refused = await Assert.ThrowsAsync<RpcException>(() => service.GetEntry(request, new FakeCall("billing", Ledger)));

        Assert.Equal(StatusCode.InvalidArgument, refused.StatusCode);
        Assert.Equal(problem, refused.Status.Detail);
    }

    [Fact]
    public void A_read_that_finds_nothing_has_its_status()
    {
        var ledger = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(new EntryNoSuchLedger()));
        var entry = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(new EntryNoSuchEntry()));
        var busy = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(new EntryReadBusy()));

        Assert.Equal((StatusCode.NotFound, "NO_SUCH_LEDGER"), (ledger.StatusCode, ledger.Trailers.GetValue("magntre-refusal")));
        Assert.Equal((StatusCode.NotFound, "NO_SUCH_ENTRY"), (entry.StatusCode, entry.Trailers.GetValue("magntre-refusal")));
        Assert.Equal(StatusCode.Aborted, busy.StatusCode);
    }
}
