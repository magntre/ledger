# 0045. `status` asks the running server for its certificate

- Status: accepted (2026-12-25)

## Context

The image has no shell and the ledger has no health service, so only the ledger's own program can answer a
health check of a container or of an operator's script. No route of the listener takes a call without a token
([ADR 0028](0028-an-incoming-call-is-checked-by-middleware-and-refusal-log-lines-are-limited.md)).

## Decision

- `status` is a command of the server's program. It makes a TLS handshake, as a caller without a certificate, with
  the address of `MAGNTRE_LISTEN`, on the loopback address where that is `0.0.0.0` or `[::]`, and closes.
- It passes only when the certificate presented is the first one of `MAGNTRE_TLS_CERTIFICATE`, byte for byte, and
  is within its dates. No name or chain is checked: the server's own certificate is the only one that will do.
- It reads those two settings only, sends no call and no credential, and opens nothing.
- The exit codes are 0 when it passes, 1 when it does not, 2 for bad usage or configuration and 3 when the TLS
  rules cannot be applied. The text of its messages may change.

## Consequences

- A pass says that the listener is up with the right certificate. It does not say that there is a key set, that
  the core accepted the registration or that the database answers.
- A certificate replaced on disk fails the check until `serve` is restarted.
- A server that has all its connections in use may not answer within the 5 seconds.

## Alternatives considered

- A second listener with readiness and counters: a port in plain text, to be guarded by whoever runs the ledger.
- A health service on the listener: a route without a token.
- A made-up call whose refusal says whether there is a key set: a refusal in the log on every check.
