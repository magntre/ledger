# 0037: An entry is appended over gRPC

Status: accepted (2026-12-25)

## Context

Ledgers and accounts are created over gRPC (ADR 0033, 0035), and an entry is what they are for. The store
already answers an append safely for a caller that resends (ADR 0010), and refuses a locked period and an
overdraft (ADR 0017, 0023). ADR 0009 and 0010 kept the store off the network until a credential maps to
allowed ledgers. A token of the platform core says the tenant and the method, not the ledgers. The core can
limit a grant to named values, which the ledger does not read yet.

## Decision

- `magntre.ledger.v1.LedgerService/AppendEntry` takes `ledger_id`, `external_id`, `posting_date` and `lines`,
  each with `account_id`, `side`, `amount` and `currency`, and answers `entry_id`. One entry a call. The scope
  `ledger.post` holds it.
- `amount` is a decimal string of minor units, taken only in the one form it prints as, so no sign, space or
  leading zero. `posting_date` is `YYYY-MM-DD`. IDs are taken only as the creates answer them. The zero value of
  `side` is refused.
- A first append and a repeat answer the same.
- A refused lock, balance rule or entry rule, and a missing ledger or account, have a status and the trailer
  `magntre-refusal`, whose value is the name of the ledger's reason in upper case with underscores, as token
  refusals are named. The contract page lists
  them, and a test compares the page with the code.
- A conflict names the stored entry in `magntre-entry-id`, an overdraft the account and currency, and a locked
  period the date. No answer or log line holds an amount or a key.
- The request limit stays 64 KiB (ADR 0033) beside the limit of 1,000 lines.
- Posting is tenant-wide: a caller granted `ledger.post` can post to every ledger of its tenant. The store is
  served before a credential maps to allowed ledgers. Restrictions by ledger are built before 0.1.

## Consequences

- Until then, a plugin granted `ledger.post` can move money out of another plugin's accounts, within their
  balance rules, and use a key that the other plugin meant to use. Each entry records who posted it (ADR 0036),
  and the journal is corrected only by new entries.
- A caller that probes keys learns another plugin's entry ID.
- Neither an entry nor a balance can be read over gRPC yet, and no entry is linked to one it corrects.
- An entry that lowers very many accounts with long histories can pass the statement timeout, and then answers
  `UNAVAILABLE` each time. Running balances are measured and decided before 0.1.

## Alternatives considered

- Restrictions first: nothing is deployed, and creating an account is already tenant-wide.
- An amount as two integers or as bytes: easy for a caller to get wrong. A 64-bit integer cannot hold the
  range (ADR 0021).
- A shared date type: the contract would depend on files outside it (ADR 0032).
- A response field that says appended or repeated: the creates have none, and it can be added.
- A batch method: it can be added.
