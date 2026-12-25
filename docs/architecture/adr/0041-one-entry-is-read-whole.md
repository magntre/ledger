# 0041: One entry is read whole

Status: accepted (2026-12-25)

## Context

A line of `ListAccountLines` shows one side of an entry, and a plugin's statement needs the other. An
`AppendEntry` that conflicts answers only the ID of the entry it conflicts with, which nothing else can read.

## Decision

- `magntre.ledger.v1.LedgerService/GetEntry` takes `ledger_id` and `entry_id`, and answers the entry's ID,
  `external_id`, posting date and lines, in the lines' own message of `AppendEntry`. The scope `ledger.read`
  holds it.
- It is answered whole. An entry has at most 1,000 lines, so there are no pages.
- A missing entry is `NO_SUCH_ENTRY`, and a missing ledger `NO_SUCH_LEDGER`. An entry of another ledger or
  tenant is a missing one.
- The time of the append and the caller are not answered. They can be added without breaking the contract.

## Consequences

- A caller that may read the tenant can read the entry that its append conflicted with, also when another plugin
  posted it (ADR 0037).

## Alternatives considered

- All lines of an entry in each line of `ListAccountLines`: a page would have no fixed size.
- Reading by `external_id`: a repeat of the append with the same content already answers the entry's ID.
