# 0049: The contract changes taken before 0.1

Status: accepted (2026-12-25)

## Context

The contract was read through before the first release, where ADR 0006 still lets it change freely. A change that
breaks a caller of `/proto` needs an ADR until that rule is checked by machine.

## Decision

- `ListAccountLines` takes `from_date` and `to_date`, named as other dates of the contract are read. The field
  numbers are those of `from` and `to`.
- A call that the ledger's time limit for a statement stops answers `DEADLINE_EXCEEDED`. `UNAVAILABLE` is left to
  a database that cannot answer now, which waiting can mend.
- A page token that cannot be used is refused with `magntre-refusal` `PAGE_TOKEN_REFUSED`, so that a caller can
  tell it from a malformed field without reading the message.

## Consequences

- Generated code and the JSON names of the two fields change. The binary wire format does not.
- A statement that the database's administrator cancels carries the same code as one stopped by the time limit,
  and is answered `DEADLINE_EXCEEDED` too.
