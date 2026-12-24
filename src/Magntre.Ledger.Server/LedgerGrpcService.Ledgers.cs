using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server;

internal sealed partial class LedgerGrpcService
{
    public override async Task<CreateLedgerResponse> CreateLedger(CreateLedgerRequest request, ServerCallContext context)
    {
        var tenant = TenantOf(context);
        if (!ExternalId.TryParse(request.ExternalId, out var key))
        {
            throw Refused(StatusCode.InvalidArgument, "external_id is not a key.");
        }

        await using var ledgers = new LedgerDbContext(database, tenant);
        var store = new LedgerStore(ledgers, CallerOf(context), time, Timeouts, ledgerLogger);
        return Answer(await store.CreateAsync(key, context.CancellationToken));
    }

    internal static CreateLedgerResponse Answer(CreateLedgerResult result) => result switch
    {
        LedgerCreated created => new CreateLedgerResponse { LedgerId = created.Id.ToString() },
        LedgerReplayed replayed => new CreateLedgerResponse { LedgerId = replayed.Id.ToString() },
        LedgerBusy => throw Refused(StatusCode.Aborted, "Another create of this key is under way. Send it again."),
    };
}
