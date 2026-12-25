using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server.Tests;

public sealed class ListAccountsTests
{
    private const string Ledger = "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f";
    private static readonly Guid Books = Guid.Parse(Ledger);

    [Fact]
    public void A_page_token_gives_back_where_the_walk_was()
    {
        var longest = new ExternalId(new string('z', ExternalId.MaxLength));

        Assert.All(
            [new ExternalId("a"), longest],
            after => Assert.Equal(after, AccountsWalk.Read(AccountsWalk.TokenFor(Books, after), Books)));
    }

    [Fact]
    public void A_token_of_another_list_is_not_read()
    {
        var token = AccountsWalk.TokenFor(Books, new ExternalId("billing:cash"));
        var lines = new LinesWalk(new(new(2026, 12, 1), Books, 0), null).TokenFor(new(Books, Books, new(2026, 12, 1), new(2026, 12, 2)));

        Assert.Null(AccountsWalk.Read(token, Guid.NewGuid()));
        Assert.Null(AccountsWalk.Read(lines, Books));
        Assert.Null(AccountsWalk.Read("*" + token, Books));
        Assert.Null(AccountsWalk.Read(token[..22], Books));
        Assert.Null(AccountsWalk.Read(new string('A', 400), Books));
    }

    [Fact]
    public void A_page_is_answered_with_each_account_and_its_rule()
    {
        var id = Guid.Parse("11111111-2222-4333-8444-555555555555");
        var accounts = Enum.GetValues<Magntre.Ledger.BalanceRule>()
            .Select(rule => new ListedAccount(id, new ExternalId($"billing:{(int)rule}"), rule))
            .ToList();

        var page = LedgerGrpcService.Answer(new AccountListRead(new AccountPage(accounts, accounts[^1].ExternalId)), Books);
        var last = LedgerGrpcService.Answer(new AccountListRead(new AccountPage([], null)), Books);

        Assert.Equal(
            [V1.BalanceRule.None, V1.BalanceRule.CreditsCoverDebits, V1.BalanceRule.DebitsCoverCredits],
            page.Accounts.Select(account => account.BalanceRule));
        Assert.Equal(("11111111-2222-4333-8444-555555555555", "billing:1"), (page.Accounts[0].AccountId, page.Accounts[0].ExternalId));
        Assert.Equal(accounts[^1].ExternalId, AccountsWalk.Read(page.NextPageToken, Books));
        Assert.Empty(last.NextPageToken);
    }

    [Theory]
    [InlineData("main", 0, "", "ledger_id is not a ledger ID.")]
    [InlineData(Ledger, -1, "", "page_size is negative.")]
    [InlineData(Ledger, 0, "next", "page_token is not a token of this list.")]
    public async Task A_malformed_field_is_answered_before_anything_is_read(string ledger, int pageSize, string pageToken, string problem)
    {
        var service = new LedgerGrpcService(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);
        var request = new ListAccountsRequest { LedgerId = ledger, PageSize = pageSize, PageToken = pageToken };

        var refused = await Assert.ThrowsAsync<RpcException>(() => service.ListAccounts(request, new FakeCall("billing", Ledger)));

        Assert.Equal(StatusCode.InvalidArgument, refused.StatusCode);
        Assert.Equal(problem, refused.Status.Detail);
        Assert.Equal(
            problem.StartsWith("page_token", StringComparison.Ordinal) ? "PAGE_TOKEN_REFUSED" : null,
            refused.Trailers.GetValue("magntre-refusal"));
    }

    [Fact]
    public void A_read_that_gives_no_page_has_its_status()
    {
        var missing = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(new AccountListNoSuchLedger(), Books));
        var busy = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(new AccountListBusy(), Books));

        Assert.Equal((StatusCode.NotFound, "NO_SUCH_LEDGER"), (missing.StatusCode, missing.Trailers.GetValue("magntre-refusal")));
        Assert.Equal(StatusCode.Aborted, busy.StatusCode);
    }
}
