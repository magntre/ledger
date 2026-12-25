# 0039: A trial balance is read in one capped statement

Status: accepted (2026-12-25)

## Context

An accounting plugin needs the balance of every account of a ledger at one date, to show a trial balance and to
build statements from it. `GetBalance` (ADR 0038) reads one account, and reads made one after another are not
one moment, so they need not balance. ADR 0019 left this read undecided.

## Decision

- `magntre.ledger.v1.LedgerService/GetTrialBalance` takes `ledger_id` and `as_of` and answers one row for each
  account and currency that has a line, with the account's ID and `external_id`, ordered by `external_id` and
  currency, plus `locked_through` and `final`. The scope `ledger.read` holds it.
- The rows come from one statement, so they are of one moment. It uses the index of ADR 0019, with no new one.
- There are no pages: pages would be read at different moments. A trial balance with more rows than the limit
  is refused whole, as `FAILED_PRECONDITION` with `TOO_MANY_ROWS`.
- The operator sets the limit with `MAGNTRE_MAX_TRIAL_BALANCE_ROWS`, from 1 to 10,000, and 5,000 if not set
  (ADR 0034). At 10,000 rows the answer stays below the 4 MiB that a gRPC client accepts by default.
- A total of one account above the largest amount is `OUT_OF_RANGE` with the account and the currency.

## Measured

PostgreSQL 19.0 on a developer's machine, 2,000,000 lines in 10,000 accounts with one currency and external IDs
of 128 characters: the statement that answers 10,000 rows took 0.22 s. The row limit bounds the answer, not the
scan, which grows with the lines of the ledger up to the statement timeout.

## Consequences

- A ledger with more accounts than the limit, such as a wallet ledger with one for each holder, has no trial
  balance. It reads balances account by account.
- A ledger with too many lines answers `UNAVAILABLE`. Stored balances per period (ADR 0019) are the answer to
  that, when a measured ledger needs them.

## Alternatives considered

- Pages over one stored snapshot: the ledger would have to keep state for a caller between calls.
- A stream: it holds a transaction and a connection open for as long as the caller takes to read.
- Totals for each currency instead of rows: a caller can not build statements from them.
