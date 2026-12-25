using System.Globalization;
using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server;

internal sealed partial class LedgerGrpcService
{
    public override async Task<ListAccountLinesResponse> ListAccountLines(ListAccountLinesRequest request, ServerCallContext context)
    {
        var tenant = TenantOf(context);
        var ledger = IdOf(request.LedgerId, "ledger_id is not a ledger ID.");
        var account = IdOf(request.AccountId, "account_id is not an account ID.");
        if (DateOf(request.From) is not { } from)
        {
            throw Refused(StatusCode.InvalidArgument, "from is not a date.");
        }

        if (DateOf(request.To) is not { } to || to < from)
        {
            throw Refused(StatusCode.InvalidArgument, "to is not a date on or after from.");
        }

        if (request.PageSize < 0)
        {
            throw Refused(StatusCode.InvalidArgument, "page_size is negative.");
        }

        var asked = new LinesAsked(ledger, account, from, to);
        LinesWalk? walk = null;
        if (request.PageToken.Length > 0)
        {
            walk = LinesWalk.Read(request.PageToken, asked)
                ?? throw Refused(StatusCode.InvalidArgument, "page_token is not a token of this list.");
        }

        await using var lines = new LedgerDbContext(database, tenant);
        var store = new LineStore(lines, Timeouts, lineLogger);
        var result = await store.AccountLinesAsync(
            new LedgerId(ledger), new AccountId(account), from, to, walk?.After, PageSizeOf(request.PageSize, reads.MaxPageSize), context.CancellationToken);
        return Answer(result, asked, walk);
    }

    internal static int PageSizeOf(int asked, int largest) => asked == 0 ? largest : Math.Min(asked, largest);

    internal static ListAccountLinesResponse Answer(AccountLinesResult result, LinesAsked asked, LinesWalk? walk) => result switch
    {
        AccountLinesRead read => Response(read.Page, asked, walk is null ? read.Page.LockedThrough : Earlier(walk.LockedThrough, read.Page.LockedThrough)),
        AccountLinesNoSuchLedger => throw NoSuchLedgerRefusal(),
        AccountLinesNoSuchAccount => throw NoSuchAccountRefusal(),
        AccountLinesBusy => throw Refused(StatusCode.Aborted, "The read waited too long for a lock. Send it again."),
    };

    private static DateOnly? Earlier(DateOnly? first, DateOnly? second) =>
        first is null || second is null ? null : first < second ? first : second;

    private static ListAccountLinesResponse Response(AccountLinePage page, LinesAsked asked, DateOnly? lockedThrough)
    {
        var response = new ListAccountLinesResponse
        {
            LockedThrough = lockedThrough is { } through ? TextOf(through) : string.Empty,
            Final = asked.To <= lockedThrough,
            NextPageToken = page.Next is { } next ? new LinesWalk(next, lockedThrough).TokenFor(asked) : string.Empty,
        };
        response.Lines.AddRange(page.Lines.Select(line => new V1.AccountLine
        {
            EntryId = line.Entry.ToString(),
            EntryExternalId = line.EntryExternalId.Value,
            PostingDate = TextOf(line.PostingDate),
            Side = line.Side == Magntre.Ledger.Side.Debit ? V1.Side.Debit : V1.Side.Credit,
            Amount = line.Amount.ToString(CultureInfo.InvariantCulture),
            Currency = line.Currency.Value,
        }));
        return response;
    }
}
