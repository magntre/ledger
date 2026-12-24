# The ledger's contract

What a plugin that calls the ledger can rely on. The contract is the `.proto` files in [`/proto`](../../proto),
package `magntre.ledger.v1`, and this page (ADR 0032). The files depend on nothing of the ledger's code: a
caller, or another implementation of the contract, copies the folder at a commit. Before 0.1 the contract can
change in any way (ADR 0006).

## Calling

A call is gRPC over TLS with a token that the platform core minted for the ledger's target and the method, sent
as `authorization: Bearer <token>`. The token, the TLS rules and how a caller finds the target that offers a
method are in the core's [token specification](https://github.com/magntre/core/blob/main/docs/spec/token.md)
and [API](https://github.com/magntre/core/blob/main/docs/spec/api.md).

The call is made for the tenant of the token, never for a field of the request. It must be a UUID in lower case
with its hyphens, such as `3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f`, and not all zeros.

A request message is at most 64 KiB, counted after decompression. Set a deadline on every call.

Each server of this repository runs at most 40 calls at once, 20 of one caller (the token's `sub`) and 10 of one
tenant, which all plugins of the tenant share (ADR 0033). It queues none: a call over a limit is refused at once.
Another implementation may set other limits.

A server of this repository stores the token's `sub` with every row that a call creates (ADR 0036), and no method
returns it. A repeat by another caller is answered as any repeat.

## Keys

A create carries a key that the caller chooses, `external_id`: 1 to 128 characters from ASCII letters, digits
and `- _ . : /`, compared byte for byte, so case matters (ADR 0022). A key is permanent. A ledger's key is
unique in its tenant, and an account's key is unique in its ledger. Keep a key until the call is answered, and
send the same key to try again: a new key is a new thing.

All plugins of a tenant share the keys of its ledgers, and all that use a ledger share the keys of its
accounts. Start a key with the plugin's own name, such as `billing:main`, and put no personal data in it.

## Scopes

A grant of a scope gives what the scope says. A method is in exactly one.

| Scope | Gives | Methods |
|---|---|---|
| `ledger.read` | every method that only reads | none yet |
| `ledger.post` | appends and reversals | none yet |
| `ledger.accounts` | creating accounts | `LedgerService/CreateAccount` |
| `ledger.ledgers` | creating ledgers | `LedgerService/CreateLedger` |
| `ledger.lock` | locking a period, and nothing else | none yet |

## Methods

### `magntre.ledger.v1.LedgerService/CreateLedger`

Creates a ledger of the tenant under `external_id` and answers its `ledger_id`, a UUID in lower case. If the
tenant already has a ledger with that key, it answers that ledger's ID and creates nothing, also when another
plugin created it. The answer is the same in both cases.

### `magntre.ledger.v1.LedgerService/CreateAccount`

Creates an account in the ledger `ledger_id` under `external_id` and answers its `account_id`, a UUID in lower
case. `ledger_id` is taken only as `CreateLedger` answers it: in lower case with its hyphens, and not all zeros.

`balance_rule` is required and never changes:

| `balance_rule` | In each currency, the account's | Such as |
|---|---|---|
| `BALANCE_RULE_NONE` | balance may be anything | an account in books |
| `BALANCE_RULE_CREDITS_COVER_DEBITS` | credits are never less than its debits | a wallet that the ledger owes |
| `BALANCE_RULE_DEBITS_COVER_CREDITS` | debits are never less than its credits | a holding of an asset |

`BALANCE_RULE_UNSPECIFIED` and any other value are `INVALID_ARGUMENT`. A malformed field is answered before the
ledger is looked up. The rule holds on the posting date of an entry and on every later date. There is no method
that appends an entry yet.

If the ledger already has an account with that key and the same rule, it answers that account's ID and creates
nothing, also when another plugin created it. If the stored account has another rule, the answer is
`ALREADY_EXISTS`, and the trailer `magntre-account-id` has that account's ID. It does not have the rule asked
for, so create the account under another key.

## Statuses

| Status | When | What the caller does |
|---|---|---|
| `INVALID_ARGUMENT` | a field is malformed | fixes the request |
| `UNAUTHENTICATED` | the token is refused; `magntre-token-reason` says why | gets a new token |
| `PERMISSION_DENIED` | the token does not list the method, or its tenant is not a UUID as above | does not send it again |
| `NOT_FOUND` | the tenant has no ledger with `ledger_id`, also when another tenant has one | does not send it again |
| `ALREADY_EXISTS` | the key has an account with another `balance_rule` | creates the account under another key |
| `ABORTED` | it waited too long for another call with the same key | sends it again after a short wait |
| `RESOURCE_EXHAUSTED` | the message is over 64 KiB, or the ledger has too many calls at once | does not send a message that large again; otherwise sends it again, waiting longer each time |
| `UNAVAILABLE` | the ledger or its database cannot answer now | sends it again, waiting longer each time |
| `INTERNAL` | a fault in the ledger, which its log records | may send it again, and reports it |

Waits have a random part, so that callers do not return together. A call answered `RESOURCE_EXHAUSTED` did not
happen. After `ABORTED`, `UNAVAILABLE`, `INTERNAL`, a deadline or no answer at all, the call may or may not have
happened: sending the same key again is safe.

## Another implementation

It registers the same scope names with the same methods, and answers as this page says. The core checks neither,
so the operator who installs one trusts it. There is no conformance kit yet, and a kit could not show how an
implementation stores its journal or keeps tenants apart.
