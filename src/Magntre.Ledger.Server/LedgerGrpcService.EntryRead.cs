using System.Globalization;
using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server;

internal sealed partial class LedgerGrpcService
{
    public override async Task<GetEntryResponse> GetEntry(GetEntryRequest request, ServerCallContext context)
    {
        var tenant = TenantOf(context);
        var ledger = IdOf(request.LedgerId, "ledger_id is not a ledger ID.");
        var entry = IdOf(request.EntryId, "entry_id is not an entry ID.");

        await using var entries = new LedgerDbContext(database, tenant);
        var store = new EntryReadStore(entries, Timeouts, entryReadLogger);
        return Answer(await store.ReadAsync(new LedgerId(ledger), new EntryId(entry), context.CancellationToken));
    }

    internal static GetEntryResponse Answer(EntryReadResult result) => result switch
    {
        EntryFound found => Response(found.Entry),
        EntryNoSuchLedger => throw NoSuchLedgerRefusal(),
        EntryNoSuchEntry => throw Refusal(
            StatusCode.NotFound, "The ledger has no entry with this entry_id.", MissingRefusal.NoSuchEntry),
        EntryReadBusy => throw Refused(StatusCode.Aborted, "The read waited too long for a lock. Send it again."),
    };

    private static GetEntryResponse Response(ReadEntry entry)
    {
        var response = new GetEntryResponse
        {
            EntryId = entry.Id.ToString(),
            ExternalId = entry.ExternalId.Value,
            PostingDate = TextOf(entry.PostingDate),
            ReversesEntryId = entry.Reverses?.ToString() ?? "",
            ReversedByEntryId = entry.ReversedBy?.ToString() ?? "",
        };
        response.Lines.AddRange(entry.Lines.Select(line => new V1.EntryLine
        {
            AccountId = line.Account.ToString(),
            Side = line.Side == Magntre.Ledger.Side.Debit ? V1.Side.Debit : V1.Side.Credit,
            Amount = line.Money.Amount.ToString(CultureInfo.InvariantCulture),
            Currency = line.Money.Currency.Value,
        }));
        return response;
    }
}
