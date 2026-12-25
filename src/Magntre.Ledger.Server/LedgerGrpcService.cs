using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;
using Magntre.Sdk.AspNetCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server;

internal sealed partial class LedgerGrpcService(
    DbContextOptions<LedgerDbContext> database,
    TimeProvider time,
    ReadLimits reads,
    ILogger<LedgerStore> ledgerLogger,
    ILogger<AccountStore> accountLogger,
    ILogger<EntryStore> entryLogger,
    ILogger<BalanceStore> balanceLogger,
    ILogger<LineStore> lineLogger,
    ILogger<AccountListStore> accountListLogger,
    ILogger<EntryReadStore> entryReadLogger,
    ILogger<PeriodLockStore> periodLockLogger,
    LockRefusals lockRefusals,
    LockCallers lockCallers,
    ILogger<LedgerGrpcService> logger) : LedgerService.LedgerServiceBase
{
    private const string AccountIdTrailer = "magntre-account-id";

    private static readonly AppendSettings Timeouts = new();

    private TenantId TenantOf(ServerCallContext context)
    {
        var claimed = context.TokenClaims().Tenant;
        if (CanonicalUuid.Read(claimed) is { } tenant)
        {
            return new TenantId(tenant);
        }

        ServeLog.TenantRefused(logger, context.Method, claimed);
        throw Refused(StatusCode.PermissionDenied, "The tenant of the token is not a tenant of a ledger.");
    }

    private static CallerName CallerOf(ServerCallContext context) => new(context.TokenClaims().Subject);

    private static RpcException Refused(StatusCode status, string detail) => new(new Status(status, detail));
}
