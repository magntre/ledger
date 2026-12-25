using System.Globalization;
using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server;

internal sealed partial class LedgerGrpcService
{
    public override async Task<GetBalanceResponse> GetBalance(GetBalanceRequest request, ServerCallContext context)
    {
        var tenant = TenantOf(context);
        var ledger = IdOf(request.LedgerId, "ledger_id is not a ledger ID.");
        var account = IdOf(request.AccountId, "account_id is not an account ID.");
        if (DateOf(request.AsOf) is not { } asOf)
        {
            throw Refused(StatusCode.InvalidArgument, "as_of is not a date.");
        }

        await using var balances = new LedgerDbContext(database, tenant);
        var store = new BalanceStore(balances, Timeouts, balanceLogger);
        return Answer(await store.BalanceAsync(new LedgerId(ledger), new AccountId(account), asOf, context.CancellationToken));
    }

    internal static GetBalanceResponse Answer(BalanceResult result) => result switch
    {
        BalanceRead read => Response(read.Balance),
        BalanceNoSuchLedger => throw NoSuchLedgerRefusal(),
        BalanceNoSuchAccount => throw Refusal(
            StatusCode.NotFound, "The ledger has no account with this account_id.", MissingRefusal.NoSuchAccount),
        BalanceTotalTooLarge tooLarge => throw new RpcException(
            new Status(StatusCode.OutOfRange, "A total of the balance is above the largest amount."),
            new Metadata { { CurrencyTrailer, tooLarge.Currency.Value } }),
        BalanceBusy => throw Refused(StatusCode.Aborted, "The read waited too long for a lock. Send it again."),
    };

    private static GetBalanceResponse Response(AccountBalance balance)
    {
        var response = new GetBalanceResponse
        {
            LockedThrough = balance.LockedThrough is { } through ? TextOf(through) : string.Empty,
            Final = balance.IsFinal,
        };
        response.Totals.AddRange(balance.Currencies.Select(totals => new CurrencyTotals
        {
            Currency = totals.Currency.Value,
            Debits = totals.Debits.ToString(CultureInfo.InvariantCulture),
            Credits = totals.Credits.ToString(CultureInfo.InvariantCulture),
        }));
        return response;
    }
}
