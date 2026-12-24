# 0030: The ledger registers its scopes with the platform core

Status: accepted (2026-12-23), partly superseded by 0032 (the scope names)

## Context

The platform core's configuration no longer names methods (core ADR 0008, core `docs/spec/api.md`). It names a
target's scopes, who is granted them and the one caller that may register the target. The target says with
`RegistryService/Register` which methods each scope holds. Until it has, the core mints no token for it.
ADR 0024 says the opposite: "A plugin cannot register itself".

## Decision

- The ledger registers its scopes when it starts and then about every 30 seconds, since the core keeps
  registrations in memory. Each registration opens a connection of its own, as each fetch of the key set
  does (ADR 0027).
- This replaces four statements of ADR 0024: that "a plugin cannot register itself"; that the registry is
  wholly the operator's configuration; that "the ledger no longer holds credentials"; and the rejection of
  "plugins that register themselves". The operator still names the one caller that may register the ledger,
  so no other plugin can take its name, and still decides who holds which scope. The configuration is
  described on the core's operator page.
- The ledger authenticates to the core with a secret, which it reads from a file. A .NET client sends the
  core no certificate until the core moves to a Go release that completes every handshake (core ADR 0004).
  Certificate authentication follows then. The secret is never logged.
- The ledger's scopes are:

  | Scope | Holds |
  |---|---|
  | `read` | every method that only reads |
  | `post` | appends and reversals |
  | `accounts` | creating accounts, whose balance rule is chosen then (ADR 0023) |
  | `ledgers` | creating ledgers |
  | `lock` | locking a period, and nothing else |

  They hold no method until the ledger serves a gRPC method. From then, each method it serves is in exactly
  one scope. From 0.1 a method is never moved to another scope or removed within a major.
- A core that cannot be reached does not stop the ledger. A call is given up after 10 seconds. After
  `UNAVAILABLE`, `DEADLINE_EXCEEDED`, `INTERNAL` or no answer the ledger tries again after 1 to 30 seconds,
  waiting longer each time, and after any other refusal after 30 seconds.
- The client is in `Magntre.Sdk.Grpc` (ADR 0027). The loop that repeats it is in `Magntre.Sdk.Tokens`, which
  needs no package for it and has the retry schedule of the key set fetch.

## Consequences

- **Whoever holds the ledger's secret decides what every scope holds, the lock included.** The core refuses a
  registration that puts a method of a marked scope into another scope too, but it accepts one that leaves
  `lock` empty and puts the lock method into `post`: a mark does not cover a method that was moved out. A
  caller that holds `post` and has a certificate could then get a token that locks a period, which cannot be
  undone. The ledger's refusal of ADR 0024 would not stop it, since that token lists no append. The ledger
  registers again within about 35 seconds. This has to be closed before the ledger serves the lock method,
  which is also when its own refusals are built.
- One secret and one target name belong to one deployment. A second ledger that registers the same target
  replaces what the first registered.
- All instances register the same scopes. During a rolling upgrade a token for a new method can be minted
  only some of the time, until the upgrade ends.
- The ledger holds a credential, which the operator has to protect and replace.

## Alternatives considered

- The operator listing the ledger's methods in the core's configuration: the core no longer takes them.
- One scope until there are methods: the lock needs a scope of its own from the start.
- Waiting until the ledger can authenticate with a certificate: no token for the ledger could be minted until
  then.
