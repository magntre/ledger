# 0025: The ledger follows the platform core's CNSA 2.0 token and connection rules

Status: accepted (2026-12-22), partly superseded by 0026 (the key exchange group of the database connection follows the rules too, and the restriction is in code, not in configuration of the image), partly superseded by 0027 (the ledger can call a core built on Go 1.27.5), partly superseded by 0031 (the tests stay in the .NET SDK image, and the image has a check of its own)

## Context

ADR 0024 has the ledger verify a token that the platform core signs, with one asymmetric algorithm that the
core's specification fixes, and leaves the connection rules to that repository. The platform core now targets
CNSA 2.0 (core ADR 0002). ADR 0024 binds a token to a certificate by its thumbprint as RFC 8705 has it, which
is SHA-256, and CNSA 2.0 asks for SHA-384.

## Decision

- A token for a caller with a certificate carries the SHA-384 thumbprint of that certificate, in the member
  that the core's token specification defines. This replaces the RFC 8705 thumbprint of ADR 0024. The rest of
  what ADR 0024 says the ledger relies on stays.
- The ledger's connections to the platform core and its plugin listener use the algorithms of the core's
  specification and no others. The ledger does not rely on the defaults of its TLS library: it restricts
  them, checks the whole certificate chain of its peer, and tests that a weaker peer is refused.

## Consequences

- The ledger needs a runtime with ML-KEM-1024 and ML-DSA-87 in TLS. Part of the restriction is configuration of
  the TLS library in the ledger's image, so a deployment that replaces that configuration can weaken it. Its
  tests must run against that image.
- A platform core built on Go 1.27.5 cannot complete these handshakes with the ledger. The ledger's first gRPC
  service can be written before then, but cannot be run against the core until the core moves to a release
  that can.
- The ledger's connection to its database is not part of this decision.

## Alternatives considered

- Keep the SHA-256 thumbprint of RFC 8705: a registered member that libraries know, below the hash size that
  CNSA 2.0 asks for.
