using System.Globalization;
using System.Text.Json;
using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server;

internal enum AppendRefusal
{
    PeriodLocked,
    Overdrawn,
    NoSuchLedger,
    NoSuchAccount,
}

internal sealed partial class LedgerGrpcService
{
    private const string RefusalTrailer = "magntre-refusal";
    private const string EntryIdTrailer = "magntre-entry-id";
    private const string LockedThroughTrailer = "magntre-locked-through";
    private const string CurrencyTrailer = "magntre-currency";
    private const string DateFormat = "yyyy-MM-dd";

    private static readonly EntrySettings Entries = new();

    public override async Task<AppendEntryResponse> AppendEntry(AppendEntryRequest request, ServerCallContext context)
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

        if (DateOf(request.PostingDate) is not { } postingDate)
        {
            throw Refused(StatusCode.InvalidArgument, "posting_date is not a date.");
        }

        try
        {
            var lines = request.Lines.Select(LineOf).ToList();
            await using var journal = new LedgerDbContext(database, tenant);
            var store = new EntryStore(journal, CallerOf(context), time, Entries, Timeouts, entryLogger);
            return Answer(await store.AppendAsync(new LedgerId(ledger), key, postingDate, lines, context.CancellationToken));
        }
        catch (EntryRejectedException rejected)
        {
            throw Answer(rejected);
        }
    }

    internal static DateOnly? DateOf(string text) =>
        DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        && date != default
            ? date
            : null;

    internal static Int128? AmountOf(string text) =>
        Int128.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
        && amount.ToString(CultureInfo.InvariantCulture) == text
            ? amount
            : null;

    internal static EntryLine LineOf(V1.EntryLine line, int position)
    {
        RpcException Malformed(string field, string what) =>
            Refused(StatusCode.InvalidArgument, $"lines[{position}].{field} is not {what}.");

        if (CanonicalUuid.Read(line.AccountId) is not { } account)
        {
            throw Malformed("account_id", "an account ID");
        }

        if (AmountOf(line.Amount) is not { } amount)
        {
            throw Malformed("amount", "an amount");
        }

        if (!CurrencyCode.TryParse(line.Currency, out var currency))
        {
            throw Malformed("currency", "a currency code");
        }

        return new EntryLine(new AccountId(account), new Money(amount, currency), SideOf(line.Side));
    }

    private static Side SideOf(V1.Side side) => side switch
    {
        V1.Side.Debit => Side.Debit,
        V1.Side.Credit => Side.Credit,
        _ => default,
    };

    internal static AppendEntryResponse Answer(AppendResult result) => result switch
    {
        Appended appended => new AppendEntryResponse { EntryId = appended.Entry.Id.ToString() },
        Replayed replayed => new AppendEntryResponse { EntryId = replayed.Entry.Id.ToString() },
        Conflict conflict => throw new RpcException(
            new Status(StatusCode.AlreadyExists, "The key has an entry with other content."),
            new Metadata { { EntryIdTrailer, conflict.Entry.Id.ToString() } }),
        Busy => throw Refused(StatusCode.Aborted, "The append waited too long for a lock. Send it again."),
        PeriodLocked locked => throw Refusal(
            StatusCode.FailedPrecondition,
            "The posting date is in a locked period.",
            AppendRefusal.PeriodLocked,
            (LockedThroughTrailer, locked.LockedThrough.ToString(DateFormat, CultureInfo.InvariantCulture))),
        Overdrawn overdrawn => throw Refusal(
            StatusCode.FailedPrecondition,
            "The entry would take an account below zero.",
            AppendRefusal.Overdrawn,
            (AccountIdTrailer, overdrawn.Account.ToString()),
            (CurrencyTrailer, overdrawn.Currency.Value)),
        AppendNoSuchLedger => throw Refusal(
            StatusCode.NotFound, "The tenant has no ledger with this ledger_id.", AppendRefusal.NoSuchLedger),
        AppendNoSuchAccount => throw Refusal(
            StatusCode.NotFound, "The ledger has no account with an account_id of a line.", AppendRefusal.NoSuchAccount),
    };

    internal static RpcException Answer(EntryRejectedException rejected) => Refusal(
        StatusCode.InvalidArgument,
        rejected.Message,
        rejected.Reason,
        rejected.Currency is { } currency ? [(CurrencyTrailer, currency.Value)] : []);

    internal static string CodeOf(Enum refusal) => JsonNamingPolicy.SnakeCaseUpper.ConvertName(refusal.ToString());

    private static RpcException Refusal(
        StatusCode status,
        string detail,
        Enum refusal,
        params ReadOnlySpan<(string Name, string Value)> trailers)
    {
        var metadata = new Metadata { { RefusalTrailer, CodeOf(refusal) } };
        foreach (var (name, value) in trailers)
        {
            metadata.Add(name, value);
        }

        return new RpcException(new Status(status, detail), metadata);
    }
}
