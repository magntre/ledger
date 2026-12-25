# 0009: Journal tables, the posting date, and the rules the database enforces on an entry

Status: accepted (2026-12-21), partly superseded by 0010 (how a repeated append is answered, the cases of `AppendResult` and the time limits of an append), and by 0011 (the append-only triggers and their start-up check are built, so the check no longer waits for them), and by 0012 (accounts are created, with a key), and by 0013 (ledgers are created, with a key), and by 0017 (period locking, which this ADR left for later, is decided), and by 0018 (a line also carries the posting date of its entry, and the trigger before each insert into `lines` stamps it), and by 0020 (`currency` is `text` with a check of 1 to 16 characters, not `character(3)` of three letters), and by 0021 (`amount` is `numeric(39,0)` with a check up to `Int128.MaxValue`, not `bigint`, and the trigger's limit for a total is the same bound), and by 0023 (a second trigger deferred to commit refuses an entry that takes an account with a balance rule below zero), and by 0037 (the store is reachable over gRPC, tenant-wide, before a credential maps to allowed ledgers)

## Context

ADR 0005 decided who may see a row, how an entry is identified and which rules the
database enforces, and left the tables, the posting date and the triggers to the
pull request that builds them. This ADR records what that pull request built. How a
repeated append is answered, and the append-only triggers, are not part of it. It also
moves one obligation of ADR 0007: the start-up check of the append-only triggers
arrives with those triggers, not with the journal tables.

## Decision

### Tables

- `entries`: `tenant_id`, `ledger_id`, `id` (v7 UUID), `external_id`, `posting_date`,
  `created_at`, `transaction_id`. Primary key `(tenant_id, ledger_id, id)`. Unique
  `(tenant_id, ledger_id, external_id)`. Foreign key `(tenant_id, ledger_id)` to
  `ledgers`.
- `lines`: `tenant_id`, `ledger_id`, `entry_id`, `position`, `account_id`, `amount`,
  `currency`, `side`. Primary key `(tenant_id, ledger_id, entry_id, position)`.
  Foreign keys `(tenant_id, ledger_id, entry_id)` to `entries` and
  `(tenant_id, ledger_id, account_id)` to `accounts`.
- `accounts`: `tenant_id`, `ledger_id`, `id` (v4 UUID), `created_at`. Primary key
  `(tenant_id, ledger_id, id)`. Foreign key to `ledgers`. Nothing in the code
  creates or reads accounts yet.
- Every key, unique index and foreign key starts with `tenant_id`, and a line repeats
  the ledger ID, so the foreign keys tie a line to the ledger of its entry and of its
  account. All three tables have forced row-level security and the one
  `tenant_isolation` policy of ADR 0005 and 0008.
- `transaction_id` is an `xid8`, the 64-bit ID of the transaction that wrote the entry,
  set by a trigger before each insert from `pg_current_xact_id()`, overwriting any value
  the caller supplies. Only the line trigger reads it.
- `external_id` uses the `"C"` collation, so uniqueness is byte-exact. `currency` is
  `character(3)`, `amount` is `bigint`, `side` is a `smallint` (1 debit, 2 credit),
  `created_at` is `timestamptz`.
- Checks: the external ID format, a posting date other than `0001-01-01`, a position
  of 0 or more, an amount above 0, a currency of three uppercase ASCII letters, a
  side of 1 or 2.

### Posting date

- An entry has a posting date, a calendar date (`date`, no time and no zone) that the
  caller chooses and the core stores as given. The core does not derive it, shift it
  or compare it with the clock.
- `default(DateOnly)` is the unset value and is refused, in code and by a check, so a
  forgotten date is never stored as year 1.
- A repeat of an append must send the date it first sent, because the date is part of
  the entry (ADR 0005: a field joins the comparison when it is added). A retry that
  crosses midnight and picks a new date is a conflict.
- Period locking and statement order, which use the date, are decided later.

### Time and identity

- The core reads the clock once per append, truncates it to whole milliseconds, mints
  the entry ID from that instant and stores the same instant as `created_at`. The
  time inside the ID and `created_at` are therefore equal.

### Triggers

- A constraint trigger on `entries`, deferred to commit and run once per entry,
  rejects an entry with no lines, a currency whose debits or credits add up to more
  than a `long` (each side is summed on its own, so the rule is the one in ADR 0004),
  and a currency whose debits differ from its credits.
- A trigger before each insert into `lines` rejects a line unless its entry row was
  written by the current transaction. It compares the entry's `transaction_id` with
  `pg_current_xact_id()` and fails closed: an entry it cannot find, or one that any
  other transaction wrote, is refused. The comparison is on the 64-bit ID, which does
  not repeat; the 32-bit `xmin` of a row repeats after 2^32 transactions and keeps its
  value when vacuum freezes the row. The ID is the top-level transaction's, so a row
  written inside a savepoint compares the same.
- The trigger that stamps `transaction_id` is a third journal trigger, on `entries`,
  before each insert.
- The two checking triggers raise `check_violation` and name the rule in the
  constraint field of the error (`entry_has_lines`, `entry_totals_fit`,
  `entry_balanced`, `line_in_entry_transaction`), so a test and a log can tell them
  apart.
- The functions run with the rights of the caller, pin `search_path` to
  `pg_catalog, public, pg_temp` (the temporary schema last, so a temporary table of the
  server role cannot stand in for `entries` or `lines`) and are not executable by
  `PUBLIC`.
- Because a function runs as its caller, the server role has `SELECT` as well as
  `INSERT` on `entries` and `lines`. It has no other right on them and none on
  `accounts`.

## Consequences

- Every entry stores 8 bytes for the transaction ID. Every line stores the tenant and
  the ledger ID as well as the entry ID, which costs about 32 bytes a line and keeps a cross-ledger line out of the database rather than
  out of the code. EF adds an index on `lines` for the foreign key to `accounts`,
  `(tenant_id, ledger_id, account_id)`, which balances will also need.
- The deferred trigger reads an entry's lines once, at commit. An entry of the
  maximum 1,000 lines costs one grouped scan of its own rows.
- The owner role can still disable or replace a trigger, and a superuser can write
  anything. The server role cannot. The schema lock (ADR 0007) refuses a start when
  a journal table is gone or one of the three journal triggers is missing, not enabled,
  of another shape (timing, events, per row, deferred, a `WHEN` condition) or running a
  function whose name, body, security mode or `search_path` differs from what this
  build installed, the body compared by a hash pinned in the code, so a later migration
  that changes a function body changes the hash in the same pull request. It does not
  look for other triggers on the tables, and it does not read grants, check
  constraints, unique indexes or foreign keys: tests show them on the migrated schema,
  and the owner role is trusted at start-up as far as ADR 0007 says. ADR 0007 expected
  the change that creates the tables to check the append-only triggers as well. Those
  triggers are not built here, so the check for them comes
  with them. The check runs at start-up only,
  so a trigger disabled while the server runs shows at the next start.
- `AppendResult` is a closed hierarchy, so a `switch` over it that misses an outcome
  does not compile. A caller that tests for `Appended` with `is` or a cast keeps
  compiling when a case is added. `Appended` is its only case until repeats are
  answered.
- A session of the server role can run `SET CONSTRAINTS ... IMMEDIATE` inside its own
  transaction, which runs the balance check early and uses it up, and then add lines to
  the entry that same transaction wrote. A deferred check cannot prevent that. It
  reaches only an entry the session wrote itself and never a stored one, because the
  line trigger refuses lines for any other entry, and the append code never does it.
- The append sets no lock timeout and no statement timeout yet, so a retry that
  arrives while the first append is still open waits until that one ends. Timeouts
  come with the repeat rules.
- A logical restore commits each table's rows on its own, so the deferred balance
  trigger and the line trigger refuse it unless it runs as one transaction or with the
  triggers off and verified afterwards. A restore into another cluster also keeps the
  stored `transaction_id` values, which that cluster's counter can reach later, so a
  session that deliberately aligns its own transaction ID with a restored entry could add
  a line to it. The operator document, not written yet, is where that goes.
- A second append with an external ID that is already stored fails on the unique index
  until the repeat rules of ADR 0005 are built. A ledger or an account that does not
  exist in the tenant fails on a foreign key. Both surface as database errors, and
  naming them is part of the plugin contract.
- `EntryStore` is not reachable from any transport. A verified credential has to map
  to an allowed set of ledgers before it may be.
- Plugins that share a ledger share its external ID space (ADR 0005). Nothing creates
  accounts or ledgers idempotently yet, and a ledger has no sequence number of its own.
- The external ID can carry personal data if a plugin puts it there, and it cannot be
  removed. The line limit is a rule of the code only and the contract does not expose
  it.
- The schema is part of ADR 0006.

## Alternatives considered

- A statement-level trigger on `lines` with a transition table: it sees all of an
  entry's lines in one statement, and misses an entry whose lines come in several
  statements or none.
- A constraint trigger on each line: it runs once per line, and cannot see an entry
  with no lines.
- Comparing the entry's `xmin` with the transaction's ID, with no column: `xmin` is 32
  bits, repeats after 2^32 transactions and keeps its original value in a frozen row, so
  a later transaction could match an old entry, and a row written in a savepoint carries
  the subtransaction's ID.
- Leaving the posting date to the clock at append: a plugin that posts a document
  dated the day before would have no way to say so.
- `date` converted with a time zone of the ledger: the core would have to know a zone
  per ledger, which is a rule of the books and not of the core.
