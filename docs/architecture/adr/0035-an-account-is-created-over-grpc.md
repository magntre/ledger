# 0035: An account is created over gRPC

Status: accepted (2026-12-24), partly superseded by 0036 (an account records the caller that created it)

## Context

ADR 0033 served the first method, and settled for every later one where the tenant comes from, what a failure
answers, what is logged and the limits. An entry needs accounts, so creating one comes next. The store already
answers it safely for a caller that resends (ADR 0012), with a balance rule that is chosen at create (ADR
0023).

## Decision

- `magntre.ledger.v1.LedgerService/CreateAccount` takes `ledger_id`, `external_id` and `balance_rule` and
  answers `account_id`. The scope `ledger.accounts` holds it. The contract stays one service, and its scopes
  divide what a caller may do.
- `balance_rule` is an enum whose zero value is refused, so a forgotten field is an error and not an account
  without a limit (ADR 0023).
- `ledger_id` is taken only in the form `CreateLedger` answers: the lower-case, 36-character form of a UUID that
  is not all zeros.
- The tenant is checked first, then the fields. Beyond the statuses of ADR 0033:

  | Case | Status |
  |---|---|
  | a field is malformed, and the message names it | `INVALID_ARGUMENT` |
  | the tenant has no such ledger, also when another tenant has it | `NOT_FOUND` |
  | the key has an account with another balance rule | `ALREADY_EXISTS` |
  | another create of the same key held a lock too long | `ABORTED` |

- `ALREADY_EXISTS` names the stored account in the trailer `magntre-account-id`, as ADR 0023 says a conflict
  does. Withholding it would hide nothing, since a caller finds it by trying each rule.

## Consequences

- A plugin that sends another plugin's key is told that plugin's account ID. Plugins that share a ledger share
  its keys (ADR 0012), and each prefixes its own.
- A plugin that takes another's key first, with another rule, does not pass its account off as the owner's: the
  owner's create answers `ALREADY_EXISTS`. With the same rule it answers `OK`.
- Nothing limits how many accounts a caller creates.
- Nothing records which plugin created an account.
- An account cannot be read over gRPC yet, and its rule cannot be changed.

## Alternatives considered

- A service for each kind of thing: the scopes already divide what a caller may do.
- Any form of a UUID for `ledger_id`: one form keeps the IDs that callers compare the same.
- A default rule when the field is left out: an account that was meant to be limited would have no limit.
- A field of the response that says the stored rule differs, in place of a status: a caller that does not read
  it would use an account with the wrong rule.
