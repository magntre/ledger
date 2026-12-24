# 0033: A ledger is created over gRPC

Status: accepted (2026-12-24), partly superseded by 0034 (the limits on calls and connections will be settings)

## Context

The ledger serves no method. Creating a ledger is the first one (ADR 0024): the store already answers it
safely for a caller that resends (ADR 0013). This method also settles what every later one shares: where the
tenant comes from, what a failure answers, what is logged, and the limits that ADR 0024 left to the first
service.

## Decision

- `magntre.ledger.v1.LedgerService/CreateLedger` takes `external_id` and answers `ledger_id`. A repeat answers
  like the create it repeats. The scope `ledger.ledgers` holds it.
- The tenant is the token's. It must be the lower-case, 36-character form of a UUID that is not all zeros. It is
  checked as text, so two tenant names of the core never become one tenant of the ledger.
- All plugins of a tenant still share the keys of its ledgers (ADR 0013). Holding a caller to some ledgers or
  key prefixes is left to the platform core's restrictions on a grant, which the ledger does not take part in
  yet.
- The statuses are:

  | Case | Status |
  |---|---|
  | the key is malformed | `INVALID_ARGUMENT` |
  | the tenant is not such a UUID | `PERMISSION_DENIED` |
  | another create of the same key held a lock too long | `ABORTED` |
  | the request message is over 64 KiB, or a limit is reached | `RESOURCE_EXHAUSTED` |
  | the database cannot be reached, or a statement or the wait for a connection times out | `UNAVAILABLE` |
  | anything else | `INTERNAL`, with no detail |

  Sending the same key again is safe after any of them, or after no answer.
- `UNAVAILABLE` and `INTERNAL` write a log line with the method, the tenant, the kind of failure and the trace
  ID, and `INTERNAL` with the stack too. It never has the key or the failure's text. A refused tenant is logged
  as well. The call's cancellation reaches the database.
- The limit on a request is on its gRPC message, decompressed, and not on the HTTP body. This replaces the body
  limit of ADR 0029: Kestrel's answers an oversized call `UNKNOWN` and logs a stack trace.
- The server keeps at most 50 database connections, and a call waits 2 seconds for one, opening it included.
  Two ledgers overlap during an upgrade, and PostgreSQL allows 100 connections by default, 3 of them for
  superusers only. Two full pools pass that. With the limits below a server uses at most 40.
- The limits on calls come in the next change, before the ledger serves a second method: the server admits 40
  calls at once, 20 of one caller and 10 of one tenant, and queues none. This answers ADR 0024, which speaks of
  appends only.

## Consequences

- An operator whose core names tenants otherwise has to rename them before its plugins can call the ledger.
- A plugin that sends another plugin's key is told that plugin's ledger ID, as before. Each prefixes its keys.
- Until the limits are built, a caller can fill the connection pool and make other calls wait.
- Four busy tenants can use all 40 calls.

## Alternatives considered

- Any tenant name of the core, mapped to a UUID by the ledger: two names could map to one tenant, or the ledger
  would have to store the mapping.
- A field that says whether the ledger already existed: nothing needs it, and a field can be added later.
- A custom error message with a reason: the status says what a caller does next.
- A queue for calls over a limit: it holds memory and hides the overload from the caller.
