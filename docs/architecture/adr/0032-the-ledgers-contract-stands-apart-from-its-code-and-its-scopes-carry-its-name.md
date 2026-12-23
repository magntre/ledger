# 0032: The ledger's contract stands apart from its code, and its scopes carry its name

Status: accepted (2026-12-24)

## Context

A plugin that calls the ledger should depend on what the ledger offers and not on this code, so that another
implementation of the same calls can take its place. The platform core knows a target by its method paths and
scope names (core ADR 0008). What two implementations share is therefore a contract: the method paths, their
messages, the scopes and the behaviour. `read` and `post` (ADR 0030) do not say which contract they belong to.

## Decision

- The contract is the `.proto` files in `/proto`, package `magntre.ledger.v1`, and the written behaviour in
  `docs/plugins/`: the formats of keys and of the tenant, each status of a call and what the caller then does,
  the scopes and which methods each holds. The files depend on nothing of the ledger's code, so another
  implementation or a caller copies the folder at a commit. Both folders come with the first method.
- The scopes are `ledger.read`, `ledger.post`, `ledger.accounts`, `ledger.ledgers` and `ledger.lock`. They hold
  what ADR 0030 gives `read`, `post`, `accounts`, `ledgers` and `lock`.
- What a scope says in words is what a grant of it gives. A new method joins a scope only when it fits those
  words, and otherwise gets a new scope.
- The server's list of scopes and their methods is the one table in code, and `docs/plugins/` says the same in
  words. From the first method, a test names every method with its scope and fails when a method of the ledger's
  services is in no scope or in two, and CI lints `/proto` with `buf`.
- A plugin that calls the ledger depends on method paths. It finds who offers them with the core's `List`, for
  each tenant, and where two targets offer them for one tenant, its configuration says which to call. It reports
  itself not ready while a method it needs is missing. The core is not told what a plugin depends on.
- The contract moves to a repository of its own, `magntre/contract-ledger`, when a second repository starts to
  call it, or before the first release, whichever comes first.
- There is no conformance kit yet. The ledger's gRPC tests use only the client generated from `/proto`, so that
  they can move into a kit with the contract.

## Consequences

- A core configuration that uses the old scope names has to use the new ones, in the target's scopes, its marks
  and its grants. Until the target lists the new names, the ledger logs that the core ignores them.
- Another implementation of the contract registers the same scope names with the same methods. The core does not
  check this, so the operator who installs one trusts it.
- A kit cannot show how an implementation stores its journal or keeps tenants apart.
- Until the contract has a repository of its own, a copy of it is pinned to a commit of the ledger.

## Alternatives considered

- Names with no prefix (ADR 0030).
- `magntre.ledger.read`: longer, and the prefix only has to name the contract.
- One repository for every contract: one owner would have to look after them all.
- The contract's own repository now: nothing else calls it yet.
- A custom proto option that gives each method its scope: it needs a `.proto` file and a reader of its own, and
  the server needs the table in C# anyway.
- A list in the core of what each plugin depends on: the caller learns it at run time from `List`.
