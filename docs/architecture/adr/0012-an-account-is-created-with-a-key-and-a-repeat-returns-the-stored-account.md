# 0012: An account is created with a key, and a repeat returns the stored account

Status: accepted (2026-12-21), partly superseded by 0013 (ledger creation is idempotent), partly superseded by 0023 (an account has a balance rule, and a repeat with another rule is a conflict)

## Context

ADR 0009 built the `accounts` table and left nothing to create or read an account, so
only a test that inserts rows by hand could append an entry. ADR 0005 and 0010 decided
how a caller makes an append safe to resend. This ADR records how an account is
created and why a create can be resent the same way.

## Decision

- An account is created in one ledger with a key: an external ID in the format of ADR
  0005, unique per ledger and stored as given in `accounts.external_id` (byte-exact
  `"C"` collation, a check of the format, and the unique index `ux_accounts_external_id`
  on `(tenant_id, ledger_id, external_id)`). The key is permanent.
- The core mints the account ID, a v4 UUID (ADR 0005), when it creates the account.
- A create returns one of four answers, a closed set like `AppendResult`:
  - `AccountCreated` with the new account ID.
  - `AccountReplayed` with the stored account ID, when the key is already in the ledger.
    Nothing is written and no ID is minted.
  - `NoSuchLedger`, when the tenant has no such ledger, including a ledger that only
    another tenant has. Nothing is written.
  - `AccountBusy`, when the create waited longer than the lock timeout of
    `AppendSettings` for a concurrent create of the same key. Nothing is written, and
    resending the same key is safe.
- The answer carries only the account ID, never the time it was created, so a caller
  that sends a key it did not create learns nothing else about the account. This
  keeps the reason ADR 0005 gave for a v4 ID.
- A repeat is always a repeat, never a conflict, because the key is the whole content
  of the create. When an account gains attributes, they join the comparison as ADR 0005
  says of an entry's fields, and a repeat with different attributes then needs a new
  answer. Adding one is additive (ADR 0006).
- The mechanism is the one of ADR 0010: the key is read first, a miss inserts, and an
  insert that meets a concurrent create of the same key (unique violation on the
  index above) is rolled back and read once more, which finds the committed account.
  A lock timeout is `AccountBusy`; other timeouts and failures stay exceptions, and
  after one the caller resends the same key.
- The server role gets `SELECT` and `INSERT` on `accounts` and nothing else, so the
  running core can neither change nor remove an account.
- A log line is written for a repeat, a retry after a race, a busy create and a missing
  ledger. Its parameters are IDs the core minted or was given as IDs, never the key.

## What this does not decide

- Plugins that share a ledger share its key space for accounts as for entries. A plugin
  that sends another plugin's key is told that plugin's account ID. The ID cannot be
  guessed, only fetched with the key. This is decided with credentials, as in ADR 0010.
- A key can carry personal data if a plugin puts it there, and it cannot be removed.
  A plugin should use opaque keys.
- There is no limit on the number of accounts of a ledger or a tenant. A limit belongs
  with credentials and the host.
- An account has no attributes: no name, type, currency, parent or closing. They are
  added, with their rules, when they are decided.
- Ledger creation is not idempotent yet. Its own ADR decides how it will be.
- The create reuses `AppendSettings`. The type is renamed when a third caller needs it.

## Consequences

- Unlike the journal, `accounts` has no triggers against update, delete and truncate.
  A chart will have to change, for example to close an account, and the rule for that
  is not decided. The owner role can change or remove an account, or its key, and
  nothing at start-up notices. Triggers on the key alone can be added later.
- The start-up check does not read the unique index, the check constraint or the grants
  (ADR 0007, ADR 0009). A catalog test of the migrated schema covers the index and the
  grants in CI, and database tests cover the key format and its byte-exact comparison.
- The migration adds `external_id` as a column that cannot be null and has no default,
  so it fails on a database that already holds account rows. Nothing created accounts
  before this change, and the 0.1 rules of ADR 0006 have not begun.
- ADR 0009 says that nothing creates or reads accounts: after this ADR something
  creates them, and nothing reads them yet. Its list of `accounts` columns gains
  `external_id`. A missing ledger is `NoSuchLedger` for a create of an account; an
  append of an entry still surfaces it as a database error.

## Alternatives considered

- The caller chooses the account ID and a repeat is a repeat of the ID. It needs no
  column, but plugins that share a ledger would pick IDs, which would no longer be
  random v4 values, and a plugin would have two rules for a retry, one for entries and
  one for accounts.
- One `INSERT ... ON CONFLICT DO SELECT` statement instead of reading first. It would
  remove the retry, but it is raw SQL that has not been tried under forced row-level
  security, and it would give accounts a different mechanism from entries.
- Triggers on `accounts` like the journal's. See Consequences.
