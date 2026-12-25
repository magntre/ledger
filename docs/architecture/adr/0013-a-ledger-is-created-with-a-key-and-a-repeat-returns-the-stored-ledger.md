# 0013: A ledger is created with a key, and a repeat returns the stored ledger

Status: accepted (2026-12-21), partly superseded by 0043 (how long a caller keeps a key)

## Context

ADR 0010 made an append safe to resend and ADR 0012 did the same for an account. A
ledger create was left as it was: it mints an ID and inserts, so a caller that does not
know whether a create succeeded cannot resend it without risking a second ledger. This
ADR gives ledger creation the same rule.

## Decision

- A ledger is created with a key: an external ID in the format of ADR 0005, unique per
  tenant and stored as given in `ledgers.external_id` (byte-exact `"C"` collation, a
  check of the format, and the unique index `ux_ledgers_external_id` on
  `(tenant_id, external_id)`). The key is permanent. The `tenant_id` column stays: it
  scopes the key, it is what row-level security and the query filter read, and the
  composite foreign keys of accounts and entries use it to keep a row from pointing at
  another tenant's ledger.
- The core mints the ledger ID, a v4 UUID, when it creates the ledger.
- A create returns one of three answers, a closed set like `AppendResult`:
  - `LedgerCreated` with the new ledger ID.
  - `LedgerReplayed` with the stored ledger ID, when the tenant already has the key.
    Nothing is written and no ID is minted.
  - `LedgerBusy`, when the create waited longer than the lock timeout of
    `AppendSettings` for a concurrent create of the same key. Nothing is written, and
    resending the same key is safe.
- The answer carries only the ledger ID, never the time it was created.
- A repeat is always a repeat, never a conflict, because the key is the whole content
  of the create. When a ledger gains attributes, they join the comparison as ADR 0005
  says of an entry's fields, and a repeat with different attributes then needs a new
  answer. Adding one is additive (ADR 0006).
- The mechanism is the one of ADR 0010 and ADR 0012: the key is read first, a miss
  inserts, and an insert that meets a concurrent create of the same key is rolled back
  and read once more. A lock timeout is `LedgerBusy`; other timeouts and failures stay
  exceptions, and after one the caller resends the same key. The retry is one helper
  used by the entry, account and ledger stores, and one recogniser names the unique
  index it watches for.
- The create takes the lock timeout from `AppendSettings` and logs through
  `ILogger<LedgerStore>`: a repeat, a retry after a race and a busy create, with IDs
  only, never the key. The create without a key is removed.
- A plugin keeps the key it sent until it has the answer. A new key is a new ledger,
  and nothing in the core can tell that two ledgers are the same books.

## What this does not decide

- All plugins of a tenant share one key space for ledgers, as they do for accounts and
  entries. A plugin that sends another plugin's key is told that plugin's ledger ID,
  and with an ID can create accounts and append entries in that ledger. The gap is
  wider than for accounts, because one ledger key reaches a whole set of books. Until
  credentials exist, each plugin prefixes its own keys (`docs/domain`).
- The likely fix is that a ledger has an owner plugin, keys are unique per owner, and
  an owner can grant other plugins the right to read or post. That needs a plugin
  identity in the credential and a grant table, and it is decided with credentials. The
  key index would then include the owner, which is additive before 0.1 (ADR 0006).
- There is no limit on the number of ledgers of a tenant. A limit belongs with
  credentials and the host.
- A ledger has no attributes: no name, currency set or period. They are added, with
  their rules, when they are decided.
- A key cannot be looked up on its own. Repeating the create is the way to learn the
  ID. A read by key is added when a caller needs it.

## Consequences

- Like accounts, `ledgers` has no triggers against update, delete and truncate. The
  owner role can change or remove a ledger or its key, and nothing at start-up
  notices.
- The start-up check does not read the unique index, the check constraint or the
  grants (ADR 0007). A catalog test of the migrated schema covers the index in CI,
  and database tests cover the key format and its byte-exact comparison.
- The migration adds `external_id` as a column that cannot be null and has no default,
  so it fails on a database that already holds ledger rows. The 0.1 rules of ADR 0006
  have not begun and nothing is deployed.
- ADR 0012 said that ledger creation is not idempotent yet. After this ADR it is.

## Alternatives considered

- Scope the key per plugin now. It needs a plugin identity and grants that are not
  designed, so the slice would grow into the credentials slice.
- A caller-chosen ledger ID. Rejected for accounts for the same reasons: plugins would
  pick IDs, and the ID would no longer be a random v4 value.
- One `INSERT ... ON CONFLICT DO SELECT` statement. Rejected for accounts and for the
  same reason here: one mechanism for all three stores.
- Triggers on `ledgers`. See Consequences.
