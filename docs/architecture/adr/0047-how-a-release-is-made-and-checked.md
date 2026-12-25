# 0047: How a release is made, and what checks its compatibility

Status: accepted (2026-12-25)

## Context

ADR 0006 says what a release may change, and that 0.1 waits for a breaking-change check on `/proto`, a test over
migrations and a template for release notes. It leaves open what they look like and what the release policy says.
The product ships as source (ADR 0031), and the server refuses a schema that does not match its build (ADR 0007).

## Decision

### Policy

- [`docs/releases.md`](../../releases.md) holds the release policy and the template for release notes. The notes of
  a release are the text of its GitHub release.
- Before 1.0 only the latest release gets fixes, and going back to an earlier one means restoring a backup taken
  before the upgrade. Both are decided again for 1.0.

### `/proto`

The check for breaking changes to `/proto` lives with the contract, in `magntre/contract-ledger` (ADR 0032), and is
built there. This repository has no such check of its own, and is to take the contract from there at a pinned
commit.

### Migrations

- Each release records its last migration and a hash of every migration file it holds. A unit test fails when one
  of those files is changed, renamed or removed.
- One database test migrates an empty database to the recorded migration, writes journal rows and migrates to the
  latest. Every stored journal value reads back unchanged, and everything the schema held is still there unchanged.
- A new constraint, unique index, trigger or policy on a table that the release had, or a new column there that is
  not nullable and has no default, fails the test, because it can refuse a write that worked. This answers what
  ADR 0006 leaves open: within a major version these count as a removal.
- With no recorded release the database test does not run.

### What stays with review

No check of the schema or of `/proto` sees behaviour: which calls are refused and with what, what makes a repeat, defaults and ordering
(ADR 0006). Tests and review hold those, and `AGENTS.md` keeps its rule that a breaking change to `/proto` needs an
ADR.

## Consequences

- A release commits its migration baseline, and a new major version replaces it.
- Within a major version a released migration cannot be corrected, only followed by another.
- The check sees only what the baseline of the latest release holds, so a change to the baseline is reviewed as a
  change to the schema.

## Alternatives considered

- Finding the last release by its git tag: a checkout without tags finds none and the check passes in silence.
- Migrating an empty database to the latest and comparing with a stored description of the schema: it never reads a
  row, and regenerating the description hides a removal.
- Reading the migration operations in a unit test: it cannot read the raw SQL.
- A `CHANGELOG` file: a second place for the same notes.
