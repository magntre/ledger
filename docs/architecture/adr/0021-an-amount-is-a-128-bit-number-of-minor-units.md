# 0021: An amount is a 128-bit number of minor units

Status: accepted (2026-12-22)

## Context

The core is meant to back any ledger, tokens included (ADR 0020). An amount has been a `long` of
minor units (ADR 0003), so every amount and every total stops at `long.MaxValue`, about 9.2e18
minor units. That is 92 quadrillion of a currency with two decimals, but only about 9.2 whole
units of a token with 18 decimals, which is a common number of decimals for a token.

The amount is stored on every line, summed by the trigger that checks an entry (ADR 0009) and by
the balance read (ADR 0019), and carried in the balance index. A change to the type of a stored
journal column is free before the 0.1 release and needs a major version after it (ADR 0006).

## Decision

- An amount is an `Int128` of minor units, and is still never negative (ADR 0003). Each total of
  an entry and each total of a balance is bounded by `Int128.MaxValue`, about 1.7e38 minor units:
  about 1.7e20 whole units of a token with 18 decimals, per currency and side.
- It is signed, not `UInt128`. Both totals are bounded by `Int128.MaxValue`, so the net (debits
  less credits) always fits in the same type. This is the reason ADR 0003 gave for `long`.
- `lines.amount` is `numeric(39,0)` with a check of `amount > 0 AND amount <= Int128.MaxValue`.
  It is not `numeric(38,0)`, which stops at 10^38 - 1. That is below `Int128.MaxValue`, so an
  amount between the two would pass the code and fail the insert with an error the core does not
  map. The trigger that checks an entry refuses a total above the same bound.
- The bound is written once. The check in the model, the check in the migration and the limit in
  the trigger are all built from `Int128.MaxValue`, which never changes.
- An amount is converted in one place each way. An EF value converter turns an `Int128` into a
  `BigInteger` and back, because Npgsql maps `BigInteger` to `numeric` and has no mapping for
  `Int128`. A balance sum is read as text and parsed into an `Int128` (ADR 0019). Neither goes
  through `decimal`: `decimal` is not allowed for money (`AGENTS.md`), and it holds only 28
  digits.
- The migration changes the column type with `ALTER COLUMN ... TYPE`. This rewrites the table
  without firing row triggers, so the append-only triggers stay on (ADR 0011). No row is updated,
  so the migration does not remove those triggers, as ADR 0005 says a migration that changes rows
  must. Nothing is lost: every `bigint` is a `numeric(39,0)` of the same value, the rewrite
  converts every row whatever the row-level security policy, and the migration runs in one
  transaction, so a row that failed to convert would leave the table as it was. It drops and
  recreates the trigger that checks an entry and its function with the new limit, so the start-up
  check names this migration as the place of its definition (ADR 0007).

## Consequences

- Measured once on PostgreSQL 19, on a local machine, with no parallel workers, over one account
  of 1,000,000 lines: the balance sum took about 150 ms over `bigint` and about 187 ms over
  `numeric(39,0)`, about 25% more. Amounts of up to six digits took the same space in both: the
  table was 50 MB and the covering index 39 MB. A `numeric` grows with its digits, and an amount
  near the bound takes about 23 bytes on disk against the 8 of a `bigint`.
- A total above `Int128.MaxValue` is still refused as `AmountOverflow`, or answered as
  `BalanceTotalTooLarge`, and never wrapped.
- Anything that reads `lines.amount` directly has to read it as text or as a `BigInteger`. The
  default `decimal` cannot hold the largest amounts.
- A 64-bit integer field cannot carry an amount. How `/proto` carries it is decided with `/proto`,
  which needs its own ADR.
- The core still does not know how many decimals an asset has (ADR 0020).
- The migration rewrites `lines` and its indexes. The core has no deployment, so this is cheap now.
- ADR 0003, ADR 0004, ADR 0005, ADR 0009 and ADR 0019 are partly superseded: their bound is
  `Int128.MaxValue`, not `long.MaxValue`, and the column is no longer `bigint`.

## Alternatives considered

- Keep `long`: about 9.2 whole units of a token with 18 decimals.
- `UInt128`: one more bit of headroom, and then the net of two totals does not fit in a signed
  type of the same width.
- `numeric(38,0)`: below `Int128.MaxValue`, see above.
- An unbounded `numeric` and `BigInteger` in the code: no fixed bound to check against, a heap
  allocation for every amount and total, and no size that a wire format could rely on.
- Two `bigint` columns, a high and a low half: every sum and comparison has to carry from one half
  to the other by hand, in SQL and in the code.
- Fewer decimals for a token than it has: the stored minor unit is then no longer the asset's, and
  amounts below it are lost.
