# 0048: The ledger's contract is kept in its own repository

Status: accepted (2026-12-25)

## Context

ADR 0032 keeps the contract in this repository until a second repository starts to call it, or before the first
release, and then moves it to `magntre/contract-ledger`. That repository now holds it.

## Decision

- The contract is changed in `magntre/contract-ledger`. This repository takes a change from there, at a commit,
  with or before the code that follows it.
- `proto/` and `docs/plugins/` here are unchanged copies of that commit, at the same paths. The build of the
  server's tests checks the SHA-256 of each file, as it does for the copies of the core's proto files (ADR 0027),
  and fails on a file in those two folders that has none.
  The image build takes no part: it does not read `docs/`.
- What only this server does, such as its default limits, is said in this repository's own documents and not in
  the copies.

## Consequences

- The server is still generated from a file in this repository, so a build needs no second repository.
- A change to the contract is two pull requests, one in each repository.
- The hashes show that a copy was not edited by mistake. They do not show that the bytes are those of the named
  commit, which a reviewer checks against that repository.
