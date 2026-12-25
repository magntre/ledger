namespace Magntre.Ledger.Persistence;

public sealed record LinePosition(DateOnly PostingDate, Guid Entry, int Position);

public sealed record AccountLine(
    Guid Entry,
    ExternalId EntryExternalId,
    DateOnly PostingDate,
    Side Side,
    Int128 Amount,
    CurrencyCode Currency);

public sealed record AccountLinePage(IReadOnlyList<AccountLine> Lines, LinePosition? Next, DateOnly? LockedThrough);
