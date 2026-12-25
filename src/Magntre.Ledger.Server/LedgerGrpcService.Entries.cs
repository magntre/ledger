using System.Globalization;
using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server;

internal enum AppendRefusal
{
    PeriodLocked,
    Overdrawn,
    AlreadyReversed,
    LinesDoNotMirror,
    DateBeforeReversedEntry,
}

internal sealed partial class LedgerGrpcService
{
    private const string EntryIdTrailer = "magntre-entry-id";
    private const string LockedThroughTrailer = "magntre-locked-through";
    private const string ReversedByTrailer = "magntre-reversed-by-entry-id";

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

        var reverses = request.ReversesEntryId.Length == 0
            ? null
            : new EntryId(IdOf(request.ReversesEntryId, "reverses_entry_id is not an entry ID."));

        try
        {
            var lines = request.Lines.Select(LineOf).ToList();
            await using var journal = new LedgerDbContext(database, tenant);
            var store = new EntryStore(journal, CallerOf(context), time, Entries, Timeouts, entryLogger);
            return Answer(await store.AppendAsync(new LedgerId(ledger), key, postingDate, lines, reverses, context.CancellationToken));
        }
        catch (EntryRejectedException rejected)
        {
            throw Answer(rejected);
        }
    }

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
            (LockedThroughTrailer, TextOf(locked.LockedThrough))),
        Overdrawn overdrawn => throw Refusal(
            StatusCode.FailedPrecondition,
            "The entry would take an account below zero.",
            AppendRefusal.Overdrawn,
            (AccountIdTrailer, overdrawn.Account.ToString()),
            (CurrencyTrailer, overdrawn.Currency.Value)),
        AppendNoSuchLedger => throw NoSuchLedgerRefusal(),
        AppendNoSuchAccount => throw Refusal(
            StatusCode.NotFound, "The ledger has no account with an account_id of a line.", MissingRefusal.NoSuchAccount),
        NoSuchReversedEntry => throw Refusal(
            StatusCode.NotFound, "The ledger has no entry with the reverses_entry_id.", MissingRefusal.NoSuchEntry),
        AlreadyReversed reversed => throw Refusal(
            StatusCode.FailedPrecondition,
            "The entry to reverse is already reversed.",
            AppendRefusal.AlreadyReversed,
            (ReversedByTrailer, reversed.ReversedBy.ToString())),
        LinesDoNotMirror => throw Refusal(
            StatusCode.InvalidArgument,
            "The lines are not those of the entry to reverse with debit and credit swapped.",
            AppendRefusal.LinesDoNotMirror),
        DateBeforeReversedEntry => throw Refusal(
            StatusCode.InvalidArgument,
            "The posting date is before that of the entry to reverse.",
            AppendRefusal.DateBeforeReversedEntry),
    };

    internal static RpcException Answer(EntryRejectedException rejected) => Refusal(
        StatusCode.InvalidArgument,
        rejected.Message,
        rejected.Reason,
        rejected.Currency is { } currency ? [(CurrencyTrailer, currency.Value)] : []);
}
