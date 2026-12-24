using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server;

internal sealed partial class LedgerGrpcService
{
    private const string AccountIdTrailer = "magntre-account-id";

    public override async Task<CreateAccountResponse> CreateAccount(CreateAccountRequest request, ServerCallContext context)
    {
        var tenant = TenantOf(context);
        if (CanonicalUuid.Read(request.LedgerId) is not { } ledger)
        {
            throw Refused(StatusCode.InvalidArgument, "ledger_id is not a ledger ID.");
        }

        if (!ExternalId.TryParse(request.ExternalId, out var key))
        {
            throw Refused(StatusCode.InvalidArgument, "external_id is not a key.");
        }

        if (RuleOf(request.BalanceRule) is not { } rule)
        {
            throw Refused(StatusCode.InvalidArgument, "balance_rule is not a balance rule.");
        }

        await using var accounts = new LedgerDbContext(database, tenant);
        var store = new AccountStore(accounts, CallerOf(context), time, Timeouts, accountLogger);
        return Answer(await store.CreateAsync(new LedgerId(ledger), key, rule, context.CancellationToken));
    }

    internal static Ledger.BalanceRule? RuleOf(V1.BalanceRule rule) => rule switch
    {
        V1.BalanceRule.None => Ledger.BalanceRule.None,
        V1.BalanceRule.CreditsCoverDebits => Ledger.BalanceRule.CreditsCoverDebits,
        V1.BalanceRule.DebitsCoverCredits => Ledger.BalanceRule.DebitsCoverCredits,
        _ => null,
    };

    internal static CreateAccountResponse Answer(CreateAccountResult result) => result switch
    {
        AccountCreated created => new CreateAccountResponse { AccountId = created.Id.ToString() },
        AccountReplayed replayed => new CreateAccountResponse { AccountId = replayed.Id.ToString() },
        AccountConflict conflict => throw new RpcException(
            new Status(StatusCode.AlreadyExists, "The key has an account with another balance_rule."),
            new Metadata { { AccountIdTrailer, conflict.Id.ToString() } }),
        NoSuchLedger => throw Refused(StatusCode.NotFound, "The tenant has no ledger with this ledger_id."),
        AccountBusy => throw Refused(StatusCode.Aborted, "Another create of this key is under way. Send it again."),
    };
}
