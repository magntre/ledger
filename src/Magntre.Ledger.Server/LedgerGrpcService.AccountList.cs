using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server;

internal sealed partial class LedgerGrpcService
{
    public override async Task<ListAccountsResponse> ListAccounts(ListAccountsRequest request, ServerCallContext context)
    {
        var tenant = TenantOf(context);
        var ledger = IdOf(request.LedgerId, "ledger_id is not a ledger ID.");
        if (request.PageSize < 0)
        {
            throw Refused(StatusCode.InvalidArgument, "page_size is negative.");
        }

        ExternalId? after = null;
        if (request.PageToken.Length > 0)
        {
            after = AccountsWalk.Read(request.PageToken, ledger)
                ?? throw Refused(StatusCode.InvalidArgument, "page_token is not a token of this list.");
        }

        await using var accounts = new LedgerDbContext(database, tenant);
        var store = new AccountListStore(accounts, Timeouts, accountListLogger);
        var result = await store.ListAsync(
            new LedgerId(ledger), after, PageSizeOf(request.PageSize, reads.MaxPageSize), context.CancellationToken);
        return Answer(result, ledger);
    }

    internal static ListAccountsResponse Answer(AccountListResult result, Guid ledger) => result switch
    {
        AccountListRead read => Response(read.Page, ledger),
        AccountListNoSuchLedger => throw NoSuchLedgerRefusal(),
        AccountListBusy => throw Refused(StatusCode.Aborted, "The read waited too long for a lock. Send it again."),
    };

    private static ListAccountsResponse Response(AccountPage page, Guid ledger)
    {
        var response = new ListAccountsResponse
        {
            NextPageToken = page.Next is { } next ? AccountsWalk.TokenFor(ledger, next) : string.Empty,
        };
        response.Accounts.AddRange(page.Accounts.Select(account => new V1.Account
        {
            AccountId = account.Id.ToString(),
            ExternalId = account.ExternalId.Value,
            BalanceRule = Listed(account.BalanceRule),
        }));
        return response;
    }

    private static V1.BalanceRule Listed(Ledger.BalanceRule rule) => rule switch
    {
        Ledger.BalanceRule.None => V1.BalanceRule.None,
        Ledger.BalanceRule.CreditsCoverDebits => V1.BalanceRule.CreditsCoverDebits,
        Ledger.BalanceRule.DebitsCoverCredits => V1.BalanceRule.DebitsCoverCredits,
        _ => throw new ArgumentOutOfRangeException(nameof(rule)),
    };
}
