using System.Globalization;
using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server;

internal enum ReadRefusal
{
    TooManyRows,
    PageTokenRefused,
}

internal sealed partial class LedgerGrpcService
{
    public override async Task<GetTrialBalanceResponse> GetTrialBalance(GetTrialBalanceRequest request, ServerCallContext context)
    {
        var tenant = TenantOf(context);
        var ledger = IdOf(request.LedgerId, "ledger_id is not a ledger ID.");
        if (DateOf(request.AsOf) is not { } asOf)
        {
            throw Refused(StatusCode.InvalidArgument, "as_of is not a date.");
        }

        await using var balances = new LedgerDbContext(database, tenant);
        var store = new BalanceStore(balances, Timeouts, balanceLogger);
        return Answer(await store.TrialBalanceAsync(new LedgerId(ledger), asOf, reads.MaxTrialBalanceRows, context.CancellationToken));
    }

    internal static GetTrialBalanceResponse Answer(TrialBalanceResult result) => result switch
    {
        TrialBalanceRead read => Response(read.Balance),
        TrialBalanceNoSuchLedger => throw NoSuchLedgerRefusal(),
        TrialBalanceTooManyRows => throw Refusal(
            StatusCode.FailedPrecondition, "The trial balance has more rows than the ledger answers in one call.", ReadRefusal.TooManyRows),
        TrialBalanceTotalTooLarge tooLarge => throw new RpcException(
            new Status(StatusCode.OutOfRange, "A total of an account is above the largest amount."),
            new Metadata
            {
                { AccountIdTrailer, tooLarge.Account.Value.ToString() },
                { CurrencyTrailer, tooLarge.Currency.Value },
            }),
        TrialBalanceBusy => throw Refused(StatusCode.Aborted, "The read waited too long for a lock. Send it again."),
    };

    private static GetTrialBalanceResponse Response(TrialBalance balance)
    {
        var response = new GetTrialBalanceResponse
        {
            LockedThrough = balance.LockedThrough is { } through ? TextOf(through) : string.Empty,
            Final = balance.IsFinal,
        };
        response.Rows.AddRange(balance.Rows.Select(row => new V1.TrialBalanceRow
        {
            AccountId = row.Account.Value.ToString(),
            ExternalId = row.ExternalId.Value,
            Currency = row.Balance.Currency.Value,
            Debits = row.Balance.Debits.ToString(CultureInfo.InvariantCulture),
            Credits = row.Balance.Credits.ToString(CultureInfo.InvariantCulture),
        }));
        return response;
    }
}
