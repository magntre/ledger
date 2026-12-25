using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server.Tests;

public sealed class ListAccountLinesTests
{
    private const string Ledger = "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f";
    private const string Account = "7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d";
    private static readonly LinesAsked Asked = new(Guid.Parse(Ledger), Guid.Parse(Account), new(2026, 12, 1), new(2026, 12, 15));
    private static readonly LinePosition Last = new(new(2026, 12, 3), Guid.Parse("11111111-2222-4333-8444-555555555555"), 7);

    [Theory]
    [InlineData(null)]
    [InlineData(20)]
    public void A_page_token_gives_back_the_walk_it_was_made_from(int? lockedDay)
    {
        var walk = new LinesWalk(Last, lockedDay is { } day ? new DateOnly(2026, 12, day) : null);

        Assert.Equal(walk, LinesWalk.Read(walk.TokenFor(Asked), Asked));
    }

    [Fact]
    public void A_page_token_of_another_list_is_not_read()
    {
        var token = new LinesWalk(Last, null).TokenFor(Asked);

        Assert.All(
            [
                Asked with { Ledger = Asked.Account },
                Asked with { Account = Asked.Ledger },
                Asked with { From = new(2026, 12, 2) },
                Asked with { To = new(2026, 12, 16) },
            ],
            other => Assert.Null(LinesWalk.Read(token, other)));
        Assert.Null(LinesWalk.Read(token[..^1], Asked));
        var before = new LinesWalk(Last with { PostingDate = new(2026, 11, 30) }, null);
        Assert.Null(LinesWalk.Read(before.TokenFor(Asked), Asked));
        Assert.Null(LinesWalk.Read(new string('*', token.Length), Asked));
        Assert.Null(LinesWalk.Read(new string('A', token.Length), Asked));
    }

    [Fact]
    public void A_page_is_answered_with_the_lock_its_walk_started_with()
    {
        var line = new Persistence.AccountLine(
            Last.Entry, new ExternalId("billing:1"), new(2026, 12, 3), Magntre.Ledger.Side.Credit, Int128.MaxValue, CurrencyCode.Parse("NZD"));
        var page = new AccountLinesRead(new AccountLinePage([line], Last, new(2026, 12, 31)));

        var first = LedgerGrpcService.Answer(page, Asked, null);
        var later = LedgerGrpcService.Answer(page, Asked, new LinesWalk(Last, new(2026, 12, 14)));

        Assert.Equal(
            new V1.AccountLine
            {
                EntryId = "11111111-2222-4333-8444-555555555555",
                EntryExternalId = "billing:1",
                PostingDate = "2026-12-03",
                Side = V1.Side.Credit,
                Amount = "170141183460469231731687303715884105727",
                Currency = "NZD",
            },
            Assert.Single(first.Lines));
        Assert.Equal("2026-12-31", first.LockedThrough);
        Assert.True(first.Final);
        Assert.Equal("2026-12-14", later.LockedThrough);
        Assert.False(later.Final);
        Assert.True(LedgerGrpcService.Answer(page, Asked, new LinesWalk(Last, Asked.To)).Final);
        var forged = LedgerGrpcService.Answer(page, Asked, new LinesWalk(Last, DateOnly.MaxValue));
        var unlocked = LedgerGrpcService.Answer(new AccountLinesRead(new AccountLinePage([], null, null)), Asked, new LinesWalk(Last, DateOnly.MaxValue));
        Assert.Equal("2026-12-31", forged.LockedThrough);
        Assert.Empty(unlocked.LockedThrough);
        Assert.False(unlocked.Final);
        Assert.Equal(new LinesWalk(Last, new(2026, 12, 14)), LinesWalk.Read(later.NextPageToken, Asked));
        Assert.Empty(LedgerGrpcService.Answer(new AccountLinesRead(new AccountLinePage([], null, null)), Asked, null).NextPageToken);
    }

    [Theory]
    [InlineData(0, 1_000)]
    [InlineData(1, 1)]
    [InlineData(1_001, 1_000)]
    [InlineData(int.MaxValue, 1_000)]
    public void A_page_is_never_larger_than_the_ledger_answers(int asked, int expected) =>
        Assert.Equal(expected, LedgerGrpcService.PageSizeOf(asked, 1_000));

    [Theory]
    [InlineData("main", Account, "2026-12-01", "2026-12-15", 0, "", "ledger_id is not a ledger ID.")]
    [InlineData(Ledger, "cash", "2026-12-01", "2026-12-15", 0, "", "account_id is not an account ID.")]
    [InlineData(Ledger, Account, "", "2026-12-15", 0, "", "from_date is not a date.")]
    [InlineData(Ledger, Account, "2026-12-15", "2026-12-01", 0, "", "to_date is not a date on or after from_date.")]
    [InlineData(Ledger, Account, "2026-12-01", "2026-12-15", -1, "", "page_size is negative.")]
    [InlineData(Ledger, Account, "2026-12-01", "2026-12-15", 0, "next", "page_token is not a token of this list.")]
    public async Task A_malformed_field_is_answered_before_anything_is_read(
        string ledger, string account, string from, string to, int pageSize, string pageToken, string problem)
    {
        var service = new LedgerGrpcService(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);
        var request = new ListAccountLinesRequest
        {
            LedgerId = ledger,
            AccountId = account,
            FromDate = from,
            ToDate = to,
            PageSize = pageSize,
            PageToken = pageToken,
        };

        var refused = await Assert.ThrowsAsync<RpcException>(
            () => service.ListAccountLines(request, new FakeCall("billing", Ledger)));

        Assert.Equal(StatusCode.InvalidArgument, refused.StatusCode);
        Assert.Equal(problem, refused.Status.Detail);
        Assert.Equal(
            problem.StartsWith("page_token", StringComparison.Ordinal) ? "PAGE_TOKEN_REFUSED" : null,
            refused.Trailers.GetValue("magntre-refusal"));
    }

    [Theory]
    [InlineData(StatusCode.NotFound, "NO_SUCH_LEDGER")]
    [InlineData(StatusCode.NotFound, "NO_SUCH_ACCOUNT")]
    [InlineData(StatusCode.Aborted, null)]
    public void A_read_that_gives_no_page_has_its_status(StatusCode status, string? refusal)
    {
        AccountLinesResult result = refusal switch
        {
            "NO_SUCH_LEDGER" => new AccountLinesNoSuchLedger(),
            "NO_SUCH_ACCOUNT" => new AccountLinesNoSuchAccount(),
            _ => new AccountLinesBusy(),
        };

        var refused = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(result, Asked, null));

        Assert.Equal(status, refused.StatusCode);
        Assert.Equal(refusal, refused.Trailers.GetValue("magntre-refusal"));
    }
}
