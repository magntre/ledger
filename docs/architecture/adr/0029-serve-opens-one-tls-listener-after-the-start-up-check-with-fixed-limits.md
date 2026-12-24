# 0029: `serve` opens one TLS listener after the start-up check, with fixed limits

Status: accepted (2026-12-23), partly superseded by 0033 (the body limit)

## Context

ADR 0024 gives the ledger a listener that accepts no call it cannot verify, ADR 0007 has the server refuse a
database that does not match it, and ADR 0028 puts the token check in front of every request. The command that
runs the server has to say in what order it starts, what it listens on, what it refuses before it does, and how
it ends.

## Decision

- `serve` starts in this order, and the first failure ends it: the TLS rules (ADR 0026) and no migration
  variable; the environment and the files; the check of `check`; the listener. The key set is fetched after the
  listener is open, and a core that is down does not stop the start.
- There is one listener, TLS only, set from `MAGNTRE_LISTEN`. The host is built empty, so no other configuration
  source can add a listener or a route. There is no plaintext port.
- A private key file that gives its group or others any permission is refused, and so is a CA file (plugin
  servers, callers, the core) that they can write. So is a certificate in one of the three CA files that is, or
  is issued by, a certificate in another of them, and a server certificate that the platform's rules refuse. A server certificate that ends within 30 days gets a warning.
- The limits on connections, streams, header and body size and on idle, handshake and header time are set in the
  code, not left to the framework's defaults, and are not configurable. The help states them.
- There is no limit per caller and no request rate until the first service. The port must not be reachable from
  untrusted hosts.
- SIGINT, SIGTERM and SIGHUP stop the server, which gives calls in progress 5 seconds. Nothing is reloaded.
- The exit code is the contract with the operator's tooling, and changing it follows ADR 0006: 0 stopped by a
  signal, 1 failed, 2 bad usage or configuration, 3 refused, 5 the start-up check could not be completed or was
  interrupted.

## Consequences

- A supervisor restarts a server whose database was not ready: `serve` does not retry the check.
- Until the keys arrive every call is refused as `KEY_SET_UNAVAILABLE`, and nothing but the log says so.
  Readiness and health probes are still to come.
- A change of a certificate, a key or a variable takes a restart.
- A key mounted with group read access, as some container platforms do by default, is refused until its mode is
  changed.
- Whoever can reach the port can use up its connections.

## Alternatives considered

- Kestrel's configuration from the environment: another variable could open a plaintext listener or load
  another certificate.
- Configurable limits: more to document and test, with no service yet to size them for.
- Waiting for the core before listening: the ledger's start would depend on the core's, and the verifier already
  refuses every call until it has keys.
- Warning about an exposed file instead of refusing it: the core and PostgreSQL refuse theirs, and a warning is
  not read.
