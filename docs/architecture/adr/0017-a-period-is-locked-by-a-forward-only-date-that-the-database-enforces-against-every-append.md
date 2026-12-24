# 0017: A period is locked by a forward-only date that the database enforces against every append

Status: accepted (2026-12-22), partly superseded by 0036 (a lock records the caller that made it)

## Context

ADR 0009 stores a posting date on every entry, chosen by the caller and never compared with the
clock, and left period locking and statement order "decided later". A book that can still change for a month that
has been reported is not provable. Other systems solve it with two kinds of lock: a soft one that a
privileged user can override, and a hard one that cannot be undone. Those that reopen a closed period
do so under approval and an audit trail. The core has no credentials yet, so it cannot tell who may
lock or override.

## Decision

- A ledger has a locked-through date, an inclusive calendar date. An entry whose posting date is on
  or before it is refused. A ledger with no lock refuses nothing.
- The lock only moves forward and cannot be reopened. This is the hard kind of lock. A correction to
  a locked period is a new entry in an open period, dated after the lock. How the core identifies an
  entry that reverses another is still open (ADR 0006).
- Locks are stored in `ledger_locks`, one row per lock: tenant, ledger, through date, time. The table
  is append-only (the same triggers as the journal, ADR 0011), under row-level security like every
  table, and the server role may only read and insert. The current lock is the row with the latest
  date, found through the primary key. A trigger refuses a row whose date is not later than the
  ledger's current lock, so the latest row and the latest date are the same row.
- The database is the one place that checks the date. A before-insert trigger on `entries` reads the
  ledger's current lock and raises a check violation named `period_is_open`, with the locked-through
  date in its message. The code only translates it: `AppendResult` has a new case, `PeriodLocked`,
  which carries the date, so a caller can choose a date after it.
- An append and a lock are serialised by a transaction-level advisory lock on the ledger. The entry
  trigger takes it shared and then reads the lock, so appends do not wait for each other. The lock
  command takes it exclusive and then writes its row, so it waits for the appends in flight and the
  appends that start after it see its row. The key is a hash of the tenant and ledger IDs, written
  the same way in the triggers and in the code, and a test fails if they differ. An advisory lock
  needs no privilege beyond the ones the server role has, and it writes nothing to disk: a row lock
  would need the right to update the table and would dirty a page on every append.
- Both triggers read the lock with a fresh snapshot for each statement, which only `READ COMMITTED`
  gives, so each refuses an append or a lock in any other isolation level.
- A repeat of an entry that is already stored is answered from the stored entry, after its period is
  locked, as ADR 0010 requires: the lookup runs before the insert, and the trigger does not run. An
  append that is refused after it waited for a lock looks the entry up once more, so a retry of an
  entry that another transaction stored in the meantime is answered from that entry and not refused.
- The lock command (`PeriodLockStore`) is idempotent. A date on or before the current lock writes
  nothing and is answered as already locked, with the current date, without taking the lock, because
  a lock that is committed stays. The command refuses a date after
  yesterday (UTC), because a period cannot end before it has begun to be closed and a lock cannot be
  taken back: a mistaken `2099-12-31` would end the ledger. This is the only place the core reads the
  clock for a date, and it bounds the date and does not derive one. The bound is checked in the
  code, not in the database: it protects the caller from a typo and is not a rule of the books.
- A lock waits at most the append lock timeout for the appends in flight and then answers busy. An
  append that waits for a lock does the same (ADR 0010).
- The start-up check (ADR 0007) pins the new table and its four triggers (the entry trigger and three on the new table), with the body of the two
  new functions pinned by hash.

## Consequences

- The lock has no caller identity and no reason, because there are no credentials to supply them. A
  column can be added later. Until credentials decide who may lock, the future host must not expose
  the lock to a caller that may also post entries.
- A soft lock, one a privileged caller can override, is not built. It can be added as another kind
  of row once credentials exist, without changing the hard lock.
- A lock that covers a week which is still open blocks every late invoice for that week for good.
  That is the point of the hard lock, and the reason the date is bounded by yesterday.
- The bound is in UTC, because the core has no time zone for a tenant. A tenant behind UTC can lock
  its own current day during the hours when UTC is already the next day.
- A caller that wants to know the date before it appends can read it (`LockedThroughAsync`).
- Locks are per ledger. A plugin that needs a lock per kind of document uses a ledger for each.
- The core assumes the database's default isolation level, `READ COMMITTED`, as it already does for
  the append. A server or role set to default to a stricter level makes every append and lock fail
  with `period_lock_needs_read_committed`.
- Every append takes one advisory lock and runs one indexed read, and a lock waits for the appends
  in flight on its ledger, so a ledger that is busy all the time makes the lock wait, up to the lock
  timeout, and then it answers busy.
