using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;
using Magntre.Sdk.AspNetCore;
using Magntre.Sdk.Tokens;

namespace Magntre.Ledger.Server;

internal enum LockRefusal
{
    LockDateTooLate,
    LockTokenAlsoAppends,
    LockTokenUnbound,
    LockCallerNotNamed,
}

internal sealed partial class LedgerGrpcService
{
    private const string LatestLockDateTrailer = "magntre-latest-lock-date";
    private static readonly IReadOnlyList<string> PostingMethods = LedgerScopes.All.Single(scope => scope.Name == "ledger.post").Methods;

    public override async Task<LockPeriodResponse> LockPeriod(LockPeriodRequest request, ServerCallContext context)
    {
        var tenant = TenantOf(context);
        RequireLockToken(context);
        var ledger = IdOf(request.LedgerId, "ledger_id is not a ledger ID.");
        if (DateOf(request.Through) is not { } through)
        {
            throw Refused(StatusCode.InvalidArgument, "through is not a date as YYYY-MM-DD.");
        }

        await using var locks = new LedgerDbContext(database, tenant);
        var store = new PeriodLockStore(locks, CallerOf(context), time, Timeouts, periodLockLogger);
        return Answer(await store.LockAsync(new LedgerId(ledger), through, context.CancellationToken));
    }

    private void RequireLockToken(ServerCallContext context)
    {
        var claims = context.TokenClaims();
        if (claims.Methods.Intersect(PostingMethods, StringComparer.Ordinal).Any())
        {
            throw TokenRefused("A token that may append an entry may not lock a period.", LockRefusal.LockTokenAlsoAppends, claims);
        }

        if (claims.CertificateThumbprint is null)
        {
            throw TokenRefused("A lock needs a token that is bound to a certificate.", LockRefusal.LockTokenUnbound, claims);
        }

        if (!lockCallers.Names.Contains(claims.Subject))
        {
            throw TokenRefused("The ledger's configuration does not name this caller as one that may lock.", LockRefusal.LockCallerNotNamed, claims);
        }
    }

    private RpcException TokenRefused(string detail, LockRefusal reason, TokenClaims claims)
    {
        lockRefusals.Record(reason, claims);
        return Refusal(StatusCode.PermissionDenied, detail, reason);
    }

    internal static LockPeriodResponse Answer(LockResult result) => result switch
    {
        Locked locked => new LockPeriodResponse { LockedThrough = TextOf(locked.Through) },
        AlreadyLocked covered => new LockPeriodResponse { LockedThrough = TextOf(covered.Through) },
        LockDateTooLate late => throw Refusal(
            StatusCode.FailedPrecondition,
            "The date is later than the latest one that can be locked.",
            LockRefusal.LockDateTooLate,
            (LatestLockDateTrailer, TextOf(late.Latest))),
        LockNoSuchLedger => throw NoSuchLedgerRefusal(),
        LockBusy => throw Refused(StatusCode.Aborted, "The lock waited too long for other calls. Send it again."),
    };
}
