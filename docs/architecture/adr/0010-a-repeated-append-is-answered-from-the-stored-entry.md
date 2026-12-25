# 0010: A repeated append is answered from the stored entry, and an append waits a bounded time

Status: accepted (2026-12-21), partly superseded by 0017 (`AppendResult` has a fifth case, `PeriodLocked`), and by 0037 (the store is reachable over gRPC, tenant-wide, before a credential maps to allowed ledgers)

## Context

ADR 0005 decided that a repeat of an append returns the original entry, that the same
external ID with other content is a conflict, and that two racing requests are
answered by the database's unique index. ADR 0009 built the tables and an append that
leaves a repeat to fail on that index, with no limit on how long an append waits. This
ADR records how the store answers a repeat, and what a caller sees when an append waits
too long. It does not decide the wire shape: how a response says "repeat" or "conflict"
belongs to the plugin contract.

## Decision

### Result

- `EntryStore.AppendAsync` returns `AppendResult`, a closed hierarchy of four cases, so
  a `switch` expression that misses one does not compile:
  - `Appended`: a new entry was stored.
  - `Replayed`: the external ID is stored with the same content. It carries the stored
    entry and nothing was written.
  - `Conflict`: the external ID is stored with other content. It carries the stored
    entry, so the caller can tell which entry holds its key. Nothing was written.
  - `Busy`: the append gave up waiting for a lock. Nothing was written.
- A request that is not well formed (an unset posting date, no lines, an unbalanced or
  zero-amount line, more lines than the limit on a new key) is an exception, as before.

### Reading a repeat

- The append first reads the entry by `(tenant, ledger, external ID)` in its own
  transaction. A hit mints no ID and writes nothing. A miss builds and stores the entry.
- A hit is compared with the request by the posting date and the lines in the order
  sent, each with account, amount, currency and side (ADR 0005, ADR 0009). The stored
  lines are counted first, and a different count is a conflict without reading any
  line. The comparison is a value of its own, never an `Entry` rebuilt from the stored
  rows, so the current line limit is not applied to a repeat.
- The line limit is applied to a request only when its key is new, so a retry of an
  entry stored under a larger limit is still answered as a repeat. Every other check of
  the entry happens before the read, because a stored entry always passes them.

### A race

- Two appends of one new key both miss. The second insert waits for the first
  transaction. If the first commits, the second fails with a unique violation on
  `ux_entries_external_id`, and the store reads again, in a new transaction, and answers
  `Replayed` or `Conflict`. Only that one violation on that index is retried, once.
  After it the row is committed, and the journal never deletes a row, so the second read
  finds it. A second violation would break that invariant and is thrown, not hidden.
- If the first transaction rolls back, the second insert goes through.

### Time limits

- `AppendSettings` holds a lock timeout (2 s by default), a statement timeout (10 s) and
  an idle-in-transaction timeout (30 s). The append sets them for its own transaction
  only. The client's command timeout is the statement timeout plus 10 s.
- Each must be at least 1 ms, so a zero can never switch one off, and at most 60 s,
  10 min and 10 min. The lock timeout must be less than the statement timeout, because
  the statement timeout also counts a lock wait: with the order reversed, a race would
  end as a cancelled statement and never as `Busy`.
- `Busy` is the lock timeout and nothing else. A statement timeout, an idle-in-transaction
  termination and a cancellation stay exceptions. For all of them, and for a connection
  that fails during the commit, the outcome is unknown, and the caller resends the same
  external ID and the same content: the answer is `Appended` if nothing was stored,
  `Replayed` if the first attempt was. A retry that changes the content, the posting
  date included, is a conflict.

### Logging

- A replay, a conflict, a retry after a race and a `Busy` are logged, with the tenant and
  ledger IDs, and the entry ID where there is one, all minted by the core. The external ID and anything the database says
  about a row are never logged. A test checks that no log method takes text, and the
  analyzer rule CA1848 is an error, so a call to the logger's extension methods fails
  the build.

## Consequences

- A conflict names the entry that holds the key. Plugins that share a ledger share its
  external ID space (ADR 0005), so a plugin can learn another plugin's entry ID and its
  creation time by probing keys. `EntryStore` is not reachable from any transport until
  a credential maps to allowed ledgers, and the answer is revisited when it is.
- An unexpected database exception reaches the caller of the store with the provider's
  text, which can carry the values of a failing row. The host must map it to an error
  that does not repeat it.
- A waiting append holds a pooled connection for at most the lock timeout. A cap on
  concurrent appends per tenant belongs to the host.
- The start-up check does not read the unique index that the race relies on. ADR 0009
  already lists what the check does not read.

## Alternatives considered

- Insert first and treat the unique violation as the only path: a repeat would mint an ID
  and would be judged after the line limit, against ADR 0005.
- Retry the violation up to three times and return `Busy` when they run out: the second
  attempt cannot fail the same way, so the loop would never run a third time.
- `Busy` for any timeout: a statement timeout can leave a commit unknown, and `Busy`
  says nothing was written.
- Settings per call: the store already holds the clock and the line limit.
