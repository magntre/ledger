# 0018: A line carries the posting date of its entry, stamped by the database

Status: accepted (2026-12-22), partly superseded by 0019 (the index also carries the amount, currency and side of each line)

## Context

A balance as of a date adds up the lines of one account that were posted on or before that date.
The date is stored on the entry (ADR 0009), so every balance would join each line to its entry to
read it. ADR 0009 expected balances to need the index on `lines` that EF adds for the foreign key to
`accounts`. Other systems that sum lines by date keep the date on the line, and one of them lets it
be edited apart from its entry, which lets the two disagree.

## Decision

- `lines` has a column `posting_date`, a calendar date, `NOT NULL`, with no default.
- The trigger before each insert into `lines` copies the date from the entry row it already reads
  to compare the transaction. It overwrites any value the caller sent, so a line cannot disagree
  with its entry, and the code, which never sends the date, needs no composite foreign key or
  second unique key on `entries`. The updates and deletes that could break the equality are already
  refused (ADR 0011).
- The trigger is replaced by one that has a name that says what it does, `stamp_line_from_entry`.
  It keeps the trigger name `line_in_entry_transaction` and the constraint name of its refusal, so
  nothing that reads the failure changes. Its body is pinned by hash in the start-up check (ADR 0007).
- The index `(tenant_id, ledger_id, account_id, posting_date)` replaces the one on the first three
  columns, which it covers, so a balance as of a date reads one index. There is no date-first
  index until a read of a whole ledger by period exists and is measured.
- No existing line is given a date. The core has no deployment that holds lines, so the migration
  is `ADD COLUMN ... NOT NULL` and fails on a database that has any, which is the cheap time to
  change a table: after the 0.1 release this would be a rewrite of the largest table (ADR 0006).

## Consequences

- Every line stores 4 more bytes and the index is 4 bytes wider.
- A direct insert by the table owner with the trigger off must supply the date itself, and the
  start-up check refuses a database where the trigger is off.
- A date is never read from a line to decide anything about the entry. The entry's date stays the
  one the period lock checks (ADR 0017).
