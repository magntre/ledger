# 0038: A balance is read over gRPC

Status: accepted (2026-12-25)

## Context

A plugin can create ledgers and accounts and append entries over gRPC, and can read none of it back. An
accounting plugin, a wallet and a payment plugin all need the balance of an account first. The store already
reads it (ADR 0019).

## Decision

- `magntre.ledger.v1.LedgerService/GetBalance` takes `ledger_id`, `account_id` and `as_of` and answers the debit
  and credit total of each currency, `locked_through` and `final`. The scope `ledger.read` holds it.
- Amounts are decimal strings of minor units, as in `AppendEntry`. A ledger with no lock has an empty
  `locked_through`. `as_of` is required: there is no default of today.
- A grant of `ledger.read` for a tenant reads every ledger of that tenant, as a grant of `ledger.post` writes
  to every one (ADR 0037), until grants can be restricted.
- A missing ledger and a missing account are told apart, as `AppendEntry` does: `NOT_FOUND` with
  `NO_SUCH_LEDGER` or `NO_SUCH_ACCOUNT`.
- A total above the largest amount is `OUT_OF_RANGE` with `magntre-currency`.
- A read that waited too long for a lock is `ABORTED`. One that runs past the statement timeout is
  `UNAVAILABLE`, as an append is, because `ABORTED` tells a caller that it waited for another call.

## Consequences

- One plugin reads the balances that another plugin's entries made in the same tenant.
- A plugin cannot list the accounts or the entries yet, so it keeps the IDs it was answered.
- A period can not be locked over gRPC yet, so `final` is true only for a lock made by other means.
- A contract that answers no names holds nothing but sums, currencies and dates.

## Alternatives considered

- A balance in one signed number per currency: the caller could not see the movement on each side, and a sign
  needs a normal side, which the ledger does not have.
- One method for several accounts or dates: nothing needs it before a trial balance, which is its own read.
- A status of its own for a missing ledger or account: the status is the same, and the trailer says which.
