# 0019: A balance is read from the lines of one account in one statement

Status: accepted (2026-12-22), partly superseded by 0021 (the totals are parsed as `Int128`, and a total
is too large above `Int128.MaxValue`) and by 0038 (a statement that runs past the statement timeout is not
answered as `BalanceBusy`, and a ledger the tenant does not have has an answer of its own) and by 0040 (the
index has two more key columns)

## Context

The core stores lines with an account, an amount, a currency, a side and, since ADR 0018, the
posting date of their entry. A plugin that shows a customer's balance, or decides whether a payment
is covered, has to ask the core, because the lines are behind row-level security and the plugins
have no access to the tables. Money is `long` minor units (ADR 0003), and the sum of many lines can
exceed `long`. A caller also needs to know whether a past date can still change, which the period
lock decides (ADR 0017).

## Decision

- `BalanceStore.BalanceAsync(ledger, account, asOf)` reads the balance of one account on one
  inclusive date: every line of the account with a posting date on or before it. It has no
  start date. A balance is cumulative, and a period's movement is two balances.
- The answer is the debit total and the credit total for each currency that has lines, ordered by
  currency. Net (debits less credits) is derived and cannot overflow, because both totals are
  non-negative. The core does not decide which side is the normal one for an account: it has no
  account types yet (ADR 0012).
- Both totals come from one statement, `SUM(amount) FILTER (WHERE side = ...)` grouped by
  currency, so they come from one snapshot. The sums are cast to text in the database and parsed
  as `long` in the code. A total above `long.MaxValue` is answered as `BalanceTotalTooLarge`, with
  the currency, and is never wrapped or rounded. There is no wider money type (AGENTS.md); a total
  of 9.2 quintillion minor units is far beyond a real ledger, and the answer says so instead.
- The answer carries the ledger's locked-through date, read just before the totals, and a
  derived `IsFinal`: the date asked for is on or before the lock. A lock that moves between the
  two reads only makes an answer that says "not final" a little out of date, and a lock waits for
  the appends in flight, so no line on or before a date the answer calls final can arrive later.
- An account the ledger does not have, including one of another tenant or another ledger, is
  answered as `BalanceNoSuchAccount`, so a typo is not read as a balance of nothing. An account
  that exists and has no lines is an empty list.
- A read runs with the append time limits (ADR 0010). A statement that runs past the statement
  timeout, or waits past the lock timeout (a migration holds the table), is answered as
  `BalanceBusy` and writes nothing, so one tenant's scan cannot hold a connection and a
  snapshot for long.
- The index of ADR 0018 on `(tenant_id, ledger_id, account_id, posting_date)` gets the amount,
  currency and side as included columns, so the read is an index-only scan that touches no heap
  page of the lines. The migration drops and recreates it. The key columns are unchanged, and
  nothing else reads the old definition. The database tests pin the key and the included columns.

## Consequences

- The read is as long as the number of lines of the account up to the date: there is no running
  balance and no checkpoint. The index-only scan makes it cheap per line, and it needs the table
  to be vacuumed so the visibility map is current, which autovacuum does for an append-only table.
  A checkpoint of balances per period is added when a measured account is too slow, and it
  would use the lock date as its boundary.
- Each line is about 15 bytes larger in the index, and every append writes it.
- The migration drops and recreates the index in one transaction, which holds a lock on `lines` while
  the index is built. That is acceptable only because the core has no deployment that holds lines
  yet and migrations may be rewritten until 0.1 (ADR 0006); a change like it after 0.1 would add the
  new index beside the old one and drop the old at the next major version.
- A balance read in the middle of an append sees the entry whole or not at all, because the lines
  of an entry are inserted in one transaction. It is not a read of an entry that is being written.
- A trial balance, which sums every account for a period, is a different read with a different
  index and is not decided here.
- The answer has no account name or type and never carries an entry or an external ID, so it
  holds nothing but the sums, currencies and dates.
