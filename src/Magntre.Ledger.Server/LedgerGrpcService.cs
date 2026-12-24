using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;
using Magntre.Sdk.AspNetCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server;

internal sealed class LedgerGrpcService(
    DbContextOptions<LedgerDbContext> database,
    TimeProvider time,
    ILogger<LedgerStore> storeLogger,
    ILogger<LedgerGrpcService> logger) : LedgerService.LedgerServiceBase
{
    private static readonly AppendSettings Timeouts = new();

    public override async Task<CreateLedgerResponse> CreateLedger(CreateLedgerRequest request, ServerCallContext context)
    {
        var claimed = context.TokenClaims().Tenant;
        if (CallTenant.Read(claimed) is not { } tenant)
        {
            ServeLog.TenantRefused(logger, context.Method, claimed);
            throw Refused(StatusCode.PermissionDenied, "The tenant of the token is not a tenant of a ledger.");
        }

        if (!ExternalId.TryParse(request.ExternalId, out var key))
        {
            throw Refused(StatusCode.InvalidArgument, "external_id is not a key.");
        }

        await using var ledgers = new LedgerDbContext(database, tenant);
        var store = new LedgerStore(ledgers, time, Timeouts, storeLogger);
        return Answer(await store.CreateAsync(key, context.CancellationToken));
    }

    internal static CreateLedgerResponse Answer(CreateLedgerResult result) => result switch
    {
        LedgerCreated created => new CreateLedgerResponse { LedgerId = created.Id.ToString() },
        LedgerReplayed replayed => new CreateLedgerResponse { LedgerId = replayed.Id.ToString() },
        LedgerBusy => throw Refused(StatusCode.Aborted, "Another create of this key is under way. Send it again."),
    };

    private static RpcException Refused(StatusCode status, string detail) => new(new Status(status, detail));
}
