# 0040: The lines of an account are listed in pages

Status: accepted (2026-12-25)

## Context

A balance says how much, and not what made it. An accounting plugin shows an account's lines of a period, and a
wallet shows a holder's history. An account can have millions of lines, so one answer can not hold them.

## Decision

- `magntre.ledger.v1.LedgerService/ListAccountLines` takes `ledger_id`, `account_id`, `from`, `to`, `page_size`
  and `page_token`, and answers lines with their entry's ID and `external_id`. The scope `ledger.read` holds it.
- Lines are ordered by posting date, entry ID and position. The index of ADR 0019 gets `entry_id` and
  `position` as key columns after `posting_date`, so a page is read from where the last one ended. This
  replaces the key that ADR 0019 named. The migration drops and recreates the index, which ADR 0006 allows
  before 0.1.
- The token holds the last line answered, the lock date of the first page, and the ledger, account and dates
  asked, so the ledger keeps nothing between calls. It is not signed: a changed token moves the start of a list
  that the caller may read anyway, within the tenant of its token.
- `final` is judged by the lock date of the first page. A lock set during a walk says nothing about pages read
  before it. A later page takes the earlier of that date and the lock it reads, so a changed token can not make
  a list look locked that is not.
- The operator sets the largest page with `MAGNTRE_MAX_PAGE_SIZE`, from 1 to 10,000, and 1,000 if not set
  (ADR 0034). A larger or zero `page_size` is answered with the largest. At 10,000 lines the answer stays below
  the 4 MiB that a gRPC client accepts by default.

## Measured

PostgreSQL 19.0 on a developer's machine, one account with 200,000 lines and external IDs of 128 characters:
the statement that answers 10,000 lines from the middle of a period took 20 ms.

## Consequences

- The order within one day is by entry ID. Entry IDs are UUIDv7 (ADR 0005), so it follows the time they were
  made closely but does not promise the order of commits.
- A walk of a period that is not locked can miss an entry appended during it. A caller that needs every line
  lists a locked period.
- Each line is about 20 bytes larger in the index.

## Alternatives considered

- Pages by offset: each page would read all the lines before it, and an append would shift lines between pages.
- A stream: it holds a transaction and a connection open for as long as the caller takes to read.
- A running balance on each line: it costs a sum of everything before the page. `GetBalance` gives the balance
  before `from`.
