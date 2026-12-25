# 0042: A period is locked over gRPC

Status: accepted (2026-12-25)

## Context

The ledger enforces a period lock (ADR 0017) that no caller can set. Accounting needs closed periods. ADR 0017
asks that the lock is not exposed to a caller that may also post.

## Decision

- `magntre.ledger.v1.LedgerService/LockPeriod` takes `ledger_id` and `through`, and answers `locked_through`.
  The scope `ledger.lock` holds it and nothing else.
- Who may lock is the platform core's grant of `ledger.lock`, for the whole tenant. The operator page marks that
  scope as for certificate callers only and as not to be held together with `ledger.post`.
- As ADR 0024 says, the ledger holds to that as far as it can see: it refuses with `PERMISSION_DENIED` a lock
  whose token also lists `AppendEntry` (`LOCK_TOKEN_ALSO_APPENDS`) or has no certificate thumbprint
  (`LOCK_TOKEN_UNBOUND`).
- The ledger also locks only for a caller that its own configuration names, by the token's `sub`, in
  `MAGNTRE_LOCK_CALLERS`. A caller it does not name is `LOCK_CALLER_NOT_NAMED`. With none named, the default,
  nobody can lock. An empty or malformed name stops the start. The list comes from configuration only, never
  from a registration or a token.
  This closes the gap that ADR 0030 said had to be closed before the ledger serves the lock method: whoever
  holds the ledger's secret could register the method under `ledger.post`, and core ADR 0008 lets a method
  moved out of a marked scope leave the mark behind.
- A new lock and a date already covered are both answered OK with the locked-through date.
- A date after yesterday (UTC) is `LOCK_DATE_TOO_LATE`, with the latest date allowed in the trailer
  `magntre-latest-lock-date`. A missing ledger is `NO_SUCH_LEDGER`, and a lock that waited too long is `ABORTED`.
- The line that logs a lock says the date.

## Consequences

- A holder of `ledger.lock` can close any ledger of its tenant, and nothing reopens it.
- A system that posts and closes periods uses two callers, and the one that closes has a certificate.
- The operator says twice who may lock: by the grant in the core and by name in the ledger. Naming another
  caller takes a restart of the ledger.
- The ledger does not see two tokens held by one program. Keeping them apart is the core's grant.

## Alternatives considered

- One caller that posts and closes: a fault in the posting program could close a ledger for good.
- Accepting the gap, since the holder of the secret can already register `AppendEntry` under `ledger.read`:
  ADR 0030 asks for it to be closed, and a lock is final (ADR 0017).
- The core fixing which methods a marked scope holds: it needs a change in the core first. It can come as a
  further defence.
- No method until a grant can name one ledger: an accounting system could not close a period until then.
