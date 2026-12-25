# The ledger's contract

What a plugin that calls a ledger can rely on, and what a server of this contract does. The contract is the
`.proto` files in [`/proto`](../../proto), package `magntre.ledger.v1`, and this page. They depend on the code of
no implementation: a caller or an implementation copies both at one commit. How the contract may change is
under [Versions](../../README.md#versions).

## Calling

A call is gRPC over TLS with a token that the platform core minted for the ledger's target and the method, sent
as `authorization: Bearer <token>`. The token, the TLS rules and how a caller finds the target that offers a
method are in the core's [token specification](https://github.com/magntre/core/blob/main/docs/spec/token.md)
and [API](https://github.com/magntre/core/blob/main/docs/spec/api.md).

The call is made for the tenant of the token, never for a field of the request. It must be a UUID in lower case
with its hyphens, such as `3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f`, and not all zeros.

This contract names no dimension of a restricted token. A server that enforces none refuses one that passes every
other check of the token with `PERMISSION_DENIED`, and `magntre-token-reason` says `RESTRICTION_NOT_ENFORCED`.

A request message is at most 64 KiB, counted after decompression. Set a deadline on every call.

A server may limit how many calls run at once: in all, of one caller (the token's `sub`) and of one tenant,
which all plugins of the tenant share. It queues no call: one over a limit is refused at once.

A repeat by another caller than the one that made the first call is answered as any repeat.

## Keys

A create and an append carry a key that the caller chooses, `external_id`: 1 to 128 characters from ASCII letters, digits
and `- _ . : /`, compared byte for byte, so case matters. A key is permanent. A ledger's key is
unique in its tenant, and an account's key and an entry's key are each unique in their ledger. Send the same key to try again: a new key
is a new thing.

Keep the key and the content of every create and append, also after it is answered, for as long as the backups of
the ledger go back, and ask the operator how long that is. Content is what it takes to send the same
call again: for an account its ledger and balance rule, for an entry its ledger, posting date and lines in their
order. Keep the order of the appends too, to send them again in it. A ledger or account that was lost is made
again with a new ID, which takes the place of the old one in what is sent after. A plugin that made it gives both
IDs to the others that use it, the one that locks periods included, so keep the old one. A ledger restored from a backup has lost what
it accepted since, and only the callers can send it again. A caller that locks periods also keeps the latest date it
locked each ledger through, or sent to lock and got no answer for. A lock set since the backup is gone too, and
nothing says so: entries dated in that period are taken again until the caller sends the lock again.

The contract sets no period, and the ledger neither enforces one nor tells it: how far the backups go back is
the operator's to say, and the operator tells whoever runs each caller.

All plugins of a tenant share the keys of its ledgers, and all that use a ledger share the keys of its
accounts and entries. Start a key with the plugin's own name, such as `billing:main`, and put no personal data in it.

## Scopes

A grant of a scope gives what the scope says. A method is in exactly one.

| Scope | Gives | Methods |
|---|---|---|
| `ledger.read` | every method that only reads | `LedgerService/GetBalance`, `LedgerService/GetTrialBalance`, `LedgerService/ListAccountLines`, `LedgerService/ListAccounts`, `LedgerService/GetEntry` |
| `ledger.post` | appends and reversals | `LedgerService/AppendEntry` |
| `ledger.accounts` | creating accounts | `LedgerService/CreateAccount` |
| `ledger.ledgers` | creating ledgers | `LedgerService/CreateLedger` |
| `ledger.lock` | locking a period, and nothing else | `LedgerService/LockPeriod` |

A caller granted `ledger.post` for a tenant can move money in every account of every ledger of that tenant,
within their balance rules, and can use any entry key of those ledgers, also one that another plugin meant to
use. A grant cannot be limited to ledgers or keys yet.

A caller granted `ledger.read` for a tenant can read every ledger and account of that tenant, whichever plugin
made them, and every line of every account.

`ledger.accounts` and `ledger.ledgers` do not read, but they reveal IDs: a create with a key that exists answers
the ID of that account or ledger, or names it in a trailer. This is a known limit.

## Methods

### `magntre.ledger.v1.LedgerService/CreateLedger`

Creates a ledger of the tenant under `external_id` and answers its `ledger_id`, a UUID in lower case. If the
tenant already has a ledger with that key, it answers that ledger's ID and creates nothing, also when another
plugin created it. The answer is the same in both cases.

### `magntre.ledger.v1.LedgerService/CreateAccount`

Creates an account in the ledger `ledger_id` under `external_id` and answers its `account_id`, a UUID in lower
case. `ledger_id` is taken only as `CreateLedger` answers it: in lower case with its hyphens, and not all zeros.
If the tenant has no ledger with it, also when another tenant has one, the answer is `NOT_FOUND`, and
`magntre-refusal` says `NO_SUCH_LEDGER`.

`balance_rule` is required and never changes:

| `balance_rule` | In each currency, the account's | Such as |
|---|---|---|
| `BALANCE_RULE_NONE` | balance may be anything | an account in books |
| `BALANCE_RULE_CREDITS_COVER_DEBITS` | credits are never less than its debits | a wallet that the ledger owes |
| `BALANCE_RULE_DEBITS_COVER_CREDITS` | debits are never less than its credits | a holding of an asset |

`BALANCE_RULE_UNSPECIFIED` and any other value are `INVALID_ARGUMENT`. A malformed field is answered before the
ledger is looked up. The rule holds on the posting date of an entry and on every later date.

If the ledger already has an account with that key and the same rule, it answers that account's ID and creates
nothing, also when another plugin created it. If the stored account has another rule, the answer is
`ALREADY_EXISTS`, and the trailer `magntre-account-id` has that account's ID. It does not have the rule asked
for, so create the account under another key.

### `magntre.ledger.v1.LedgerService/AppendEntry`

Appends one entry to the ledger `ledger_id` under `external_id` and answers its `entry_id`, a UUID in lower
case. The entry is stored whole or not at all, and is never changed afterwards.

| Field | Rules |
|---|---|
| `ledger_id`, `account_id` | as the creates answer them |
| `external_id` | a key, as under [Keys](#keys), unique among the entries of the ledger |
| `posting_date` | `YYYY-MM-DD`, any date but `0001-01-01` |
| `lines` | at least one and at most 1,000; their order is part of the entry |
| `reverses_entry_id` | empty, or the `entry_id` of an entry of the ledger that this entry reverses in full (see [Reversing an entry](#reversing-an-entry)). Taken only as `AppendEntry` answers it: in lower case with its hyphens, and not all zeros |
| `side` | `SIDE_DEBIT` or `SIDE_CREDIT`; any other value, also an unknown number, is refused with `UNDEFINED_SIDE` |
| `amount` | minor units as a decimal number: digits only, no sign, space or leading zero, above zero and at most 170141183460469231731687303715884105727. `0` is refused with `ZERO_AMOUNT_LINE`; any other text that breaks this, such as an empty one or `007`, is a malformed field |
| `currency` | 1 to 16 characters: `A` to `Z` and digits, starting with a letter, with a single `.`, `-` or `_` between them |

In each currency the debits equal the credits, and each side's total is at most the largest amount. The request
limit of 64 KiB and the line limit both apply, whichever is reached first: 600 lines fit whatever their
amounts and currency codes, and 1,000 fit when no amount has more than 16 digits and no code more than three
characters.

Neither the ledger nor this contract knows how many decimal places a currency has. An `amount` counts minor units, and
what the minor unit of a code is, the callers of a ledger agree on. Nothing records it and nothing converts, so
all who use a ledger have to agree on it.

A request that repeats the stored entry of its key, with the same posting date, the same lines in the same
order and the same `reverses_entry_id`, appends nothing and answers that entry's `entry_id`, the same as the first time, also when the period is
locked by then. So send the same key and content again.

An entry that lowers very many accounts with long histories can take longer than the ledger allows, and then
answers `DEADLINE_EXCEEDED` each time it is sent.

| Case | Status | Trailers | What the caller does |
|---|---|---|---|
| appended, or a repeat | `OK` | | |
| the key has an entry with other content | `ALREADY_EXISTS` | `magntre-entry-id` | fixes its records. It never sends the same payment under a new key |
| waited too long for a lock, on the same key or a busy account | `ABORTED` | | sends it again, waiting longer each time |
| the posting date is locked | `FAILED_PRECONDITION` | `magntre-refusal`, `magntre-locked-through` | chooses a later date. The key is not used |
| an account would go below zero | `FAILED_PRECONDITION` | `magntre-refusal`, `magntre-account-id`, `magntre-currency` | sends the same entry after a credit |
| no such ledger or account | `NOT_FOUND` | `magntre-refusal` | creates it, then sends the same key |
| the entry to reverse is already reversed | `FAILED_PRECONDITION` | `magntre-refusal`, `magntre-reversed-by-entry-id` | does not send it again; reads that entry with `GetEntry` |
| no entry to reverse | `NOT_FOUND` | `magntre-refusal` | fixes the request |
| the reversal is not a mirror, or is dated too early | `INVALID_ARGUMENT` | `magntre-refusal` | fixes the request |
| the entry breaks a rule, or a `side` is neither debit nor credit | `INVALID_ARGUMENT` | `magntre-refusal`, and `magntre-currency` where one applies | fixes the request |
| a field is malformed, and the message names it | `INVALID_ARGUMENT` | | fixes the request |

#### Reversing an entry

An entry is never changed or removed. To undo one, append a new entry whose `reverses_entry_id` is its `entry_id`
and whose lines are its lines with debit and credit swapped: each as many times as in that entry, in any order.
The posting date is in an open period and not before that of the entry it reverses. Every other rule
of an append applies.

The entry to reverse may be in a locked period, and the reversal is then dated after the lock. In a ledger locked
through `2026-12-31`, an entry of `2026-12-15` is reversed by one dated `2027-01-02`.

An entry is reversed at most once by an entry that names it. `ALREADY_REVERSED` is permanent: do not send the
request again, under this key or another. Read the entry of `magntre-reversed-by-entry-id`, which takes
`ledger.read`: it may be the undo you meant to make. A reversal can itself be reversed, which is how an undo is
taken back. The first entry stays reversed by the first reversal, so to book it anew, append an ordinary entry
without `reverses_entry_id`.

#### Order of refusals

An append that breaks more than one rule is answered for the first of these:

1. the token, its scope, the limit on calls at once and the size of the request;
2. a malformed field: `ledger_id`, `external_id`, `posting_date`, `reverses_entry_id`, then line by line
   `account_id`, `amount`, `currency` and `side`. A `side` that is neither debit nor credit is refused at this
   step too, but with `magntre-refusal` `UNDEFINED_SIDE`;
3. `NO_LINES`;
4. line by line in their order: `ZERO_AMOUNT_LINE`, or `AMOUNT_OVERFLOW` when this line takes the total of its side
   in its currency past the largest amount;
5. `UNBALANCED`;
6. a repeat, or other content under a used key;
7. `TOO_MANY_LINES`;
8. for a reversal: `NO_SUCH_LEDGER` or `NO_SUCH_ENTRY`, then `ALREADY_REVERSED`, `LINES_DO_NOT_MIRROR` and
   `DATE_BEFORE_REVERSED_ENTRY`;
9. `PERIOD_LOCKED`;
10. `NO_SUCH_LEDGER`;
11. `NO_SUCH_ACCOUNT`;
12. `OVERDRAWN`.

Every step sees only the tenant's own ledgers: a ledger of another tenant has no key, entry or lock for this
call.

#### Refusal codes

The trailer `magntre-refusal` holds one of these:

| Code | When |
|---|---|
| `NO_LINES` | the entry has no line |
| `TOO_MANY_LINES` | the entry has more than 1,000 lines |
| `ZERO_AMOUNT_LINE` | a line's amount is zero |
| `UNDEFINED_SIDE` | a line's `side` is neither debit nor credit |
| `UNBALANCED` | debits and credits differ in the currency of `magntre-currency` |
| `AMOUNT_OVERFLOW` | a side's total in the currency of `magntre-currency` is too large |
| `PERIOD_LOCKED` | the posting date is on or before `magntre-locked-through`, a date as `YYYY-MM-DD` |
| `TOO_MANY_ROWS` | the trial balance has more rows than the ledger answers in one call |
| `OVERDRAWN` | the account of `magntre-account-id` would break its balance rule in `magntre-currency` |
| `NO_SUCH_LEDGER` | the tenant has no ledger with `ledger_id`, also when another tenant has one |
| `NO_SUCH_ACCOUNT` | the ledger has no account with the `account_id` of the request, or of a line |
| `NO_SUCH_ENTRY` | the ledger has no entry with `entry_id`, or with `reverses_entry_id` |
| `ALREADY_REVERSED` | an entry already reverses that of `reverses_entry_id`; `magntre-reversed-by-entry-id` has its ID |
| `LINES_DO_NOT_MIRROR` | the lines are not those of the reversed entry with debit and credit swapped |
| `DATE_BEFORE_REVERSED_ENTRY` | the posting date is before that of the reversed entry |
| `PAGE_TOKEN_REFUSED` | the `page_token` of a list cannot be used |
| `LOCK_DATE_TOO_LATE`, `LOCK_TOKEN_ALSO_APPENDS`, `LOCK_TOKEN_UNBOUND`, `LOCK_CALLER_NOT_NAMED` | a lock is refused (see `LockPeriod`) |

With `AMOUNT_OVERFLOW`, `magntre-currency` is that of the line at which step 4 refused. With
`OVERDRAWN`, of the accounts that would break their rule the trailers name the one with the lowest `account_id`,
compared as text, and of its currencies the lowest, compared byte for byte. With `UNBALANCED`, if several currencies
differ, `magntre-currency` names one of them, and which one is not promised.

### `magntre.ledger.v1.LedgerService/GetBalance`

Answers the balance of the account `account_id` of the ledger `ledger_id` on the date `as_of`: the sums of every
line of the account with a posting date on or before it. A period's movement is two balances. The first day of
the period is left out of the first one by asking for the day before it.

`ledger_id` and `account_id` are taken as the creates answer them. `as_of` is required: `YYYY-MM-DD`, any date but
`0001-01-01`.

| Field of the answer | Holds |
|---|---|
| `totals` | one `currency`, `debits` and `credits` for each currency that has a line, ordered by `currency`, compared byte for byte. Empty if the account has none |
| `locked_through` | the date through which the ledger is locked, as `YYYY-MM-DD`; empty if it has no lock |
| `final` | true if `as_of` is on or before `locked_through`, so that no entry can change this answer any more |

`debits` and `credits` are minor units as decimal numbers, from 0 to 170141183460469231731687303715884105727.
Read them as integers of that size: a floating-point number loses units. The ledger does not say which side an
account normally has.

| Case | Status | Trailers | What the caller does |
|---|---|---|---|
| read | `OK` | | |
| a field is malformed, and the message names it | `INVALID_ARGUMENT` | | fixes the request |
| the tenant has no such ledger (`NO_SUCH_LEDGER`), or the ledger no such account (`NO_SUCH_ACCOUNT`) | `NOT_FOUND` | `magntre-refusal` | fixes the request |
| a total is above the largest amount | `OUT_OF_RANGE` | `magntre-currency` | does not send it again: the account's totals up to that date do not fit |
| waited too long for a lock | `ABORTED` | | sends it again, waiting longer each time |

An account with so many lines that they cannot be summed in the time the ledger allows answers `DEADLINE_EXCEEDED`
each time.

### `magntre.ledger.v1.LedgerService/GetTrialBalance`

Answers the debit and credit totals of every account of the ledger `ledger_id`, counting every line with a
posting date on or before `as_of` (`YYYY-MM-DD`, required, any date but `0001-01-01`). The whole answer is read at one moment, so in each
currency the debits of its rows add up to the credits. A sum over the rows can be above the largest amount.

| Field of the answer | Meaning |
|---|---|
| `rows` | one `account_id`, `external_id`, `currency`, `debits` and `credits` for each account and currency that has a line, ordered by `external_id` and then `currency`, both by their ASCII codes. An account with no line is left out |
| `locked_through`, `final` | as in `GetBalance` |

There are no pages. The ledger answers at most 5,000 rows unless its operator has set another number, up to
10,000, and refuses a trial balance with more rather than answering part of it. An answer of 10,000 rows is
below 4 MiB.

| Case | Status | Trailers | What the caller does |
|---|---|---|---|
| read | `OK` | | |
| a field is malformed, and the message names it | `INVALID_ARGUMENT` | | fixes the request |
| the tenant has no such ledger (`NO_SUCH_LEDGER`) | `NOT_FOUND` | `magntre-refusal` | fixes the request |
| more rows than the ledger answers (`TOO_MANY_ROWS`) | `FAILED_PRECONDITION` | `magntre-refusal` | asks the operator for more rows, or reads account by account with `GetBalance`, whose answers are of different moments and need not balance |
| a total of an account is above the largest amount | `OUT_OF_RANGE` | `magntre-account-id`, `magntre-currency` | does not send it again |
| waited too long for a lock | `ABORTED` | | sends it again, waiting longer each time |

A ledger with so many lines that they cannot be summed in the time the ledger allows answers `DEADLINE_EXCEEDED`
each time.

### `magntre.ledger.v1.LedgerService/ListAccountLines`

Lists the lines of the account `account_id` of the ledger `ledger_id` with a posting date from `from_date` to
`to_date`,
both included, a page at a time. Lines are ordered by posting date, then by `entry_id`, then by their place in
the entry. The order of the entry IDs of one day is not a promise of the order they were appended in.

`from_date` and `to_date` are required and written as `as_of` is. A `to_date` before `from_date` is malformed.
`page_size` is the most lines to answer: 0 asks for the most the ledger answers, which is 1,000 unless its operator
has set another number, up to 10,000, and a larger number is lowered to it. A negative one is malformed.
`page_token` is empty for the first page.

| Field of the answer | Holds |
|---|---|
| `lines` | each with `entry_id`, `entry_external_id`, `posting_date`, `side` (`SIDE_DEBIT` or `SIDE_CREDIT`), `amount` in minor units, as large as a total of `GetBalance`, and `currency` |
| `next_page_token` | empty on the last page. Otherwise send it as `page_token` for the next one |
| `locked_through` | the date through which the ledger was locked when the first page was read, never later than it is locked now; empty if it had no lock |
| `final` | true if `to_date` is on or before `locked_through` |

A lock set during a walk does not make its later pages `final`: start a new list to see it.

Ask until `next_page_token` is empty: a page can hold fewer lines than asked, or none. Do not read or change a
token. It is good for the same `ledger_id`, `account_id`, `from_date` and `to_date`, and `page_size` may change
from page to page. No lifetime is promised for a token. A token that the ledger cannot use, such as one of another
list or of another release of the server, is refused with `PAGE_TOKEN_REFUSED`: start again from the first page.

Each page is read at its own moment. If `final` is true, the pages together are every line of the period, and
they will not change. Otherwise an entry appended during the walk may be in a later page, or, if it sorts before
where the walk has got to, in none, so the lines need not add up to a balance read before or after.

| Case | Status | Trailers | What the caller does |
|---|---|---|---|
| read | `OK` | | |
| a field is malformed, and the message names it | `INVALID_ARGUMENT` | | fixes the request |
| the page token cannot be used (`PAGE_TOKEN_REFUSED`) | `INVALID_ARGUMENT` | `magntre-refusal` | starts again from the first page |
| the tenant has no such ledger (`NO_SUCH_LEDGER`), or the ledger no such account (`NO_SUCH_ACCOUNT`) | `NOT_FOUND` | `magntre-refusal` | fixes the request |
| waited too long for a lock | `ABORTED` | | sends it again, waiting longer each time |

### `magntre.ledger.v1.LedgerService/ListAccounts`

Lists the accounts of the ledger `ledger_id`, a page at a time, ordered by `external_id`, compared byte for byte.
`page_size`, `page_token` and `next_page_token` work as in `ListAccountLines`; a token is good for the same
`ledger_id`. Each of `accounts` has `account_id`, `external_id` and `balance_rule`.

An account created during a walk is in a later page if its `external_id` sorts after where the walk has got to,
and otherwise in none.

| Case | Status | Trailers | What the caller does |
|---|---|---|---|
| read | `OK` | | |
| a field is malformed, and the message names it | `INVALID_ARGUMENT` | | fixes the request |
| the page token cannot be used (`PAGE_TOKEN_REFUSED`) | `INVALID_ARGUMENT` | `magntre-refusal` | starts again from the first page |
| the tenant has no such ledger (`NO_SUCH_LEDGER`) | `NOT_FOUND` | `magntre-refusal` | fixes the request |
| waited too long for a lock | `ABORTED` | | sends it again, waiting longer each time |

### `magntre.ledger.v1.LedgerService/GetEntry`

Reads the entry `entry_id` of the ledger `ledger_id`: its `entry_id`, `external_id`, `posting_date` as `YYYY-MM-DD`
and `lines`. Each line has `account_id`, `side`, `amount` and `currency` as `AppendEntry` takes them, in the order
they were appended in. `reverses_entry_id` is the entry this one reverses and `reversed_by_entry_id` the entry
that reverses it, each empty if there is none. It is how the other side of a line of `ListAccountLines`, and the entry
that an `AppendEntry` conflicts with, are read.

| Case | Status | Trailers | What the caller does |
|---|---|---|---|
| read | `OK` | | |
| a field is malformed, and the message names it | `INVALID_ARGUMENT` | | fixes the request |
| the tenant has no such ledger (`NO_SUCH_LEDGER`), or the ledger no such entry (`NO_SUCH_ENTRY`) | `NOT_FOUND` | `magntre-refusal` | fixes the request |
| waited too long for a lock | `ABORTED` | | sends it again, waiting longer each time |

### `magntre.ledger.v1.LedgerService/LockPeriod`

Locks a ledger through a date: from then on no entry is appended with a posting date on or before it, by any
caller. A lock only moves forward. Nothing in the contract reopens one, so a correction to a locked period is a
new entry dated in an open one.

A caller granted `ledger.lock` can lock every ledger of its tenant. A grant cannot be limited to one ledger yet.
The ledger refuses a lock whose token has no certificate thumbprint, or also lists `LedgerService/AppendEntry`, so
that a fault in a posting program cannot close a ledger for good. So the caller that locks has a certificate and does
not post. The ledger also locks only for a caller that the operator names, by the token's `sub`, in the ledger's
configuration. A lock request that breaks several rules is answered for the first of these: the token, the scope
`ledger.lock`, the limit on calls at once and the size of the request, as for an append; then
`LOCK_TOKEN_ALSO_APPENDS`, `LOCK_TOKEN_UNBOUND` and `LOCK_CALLER_NOT_NAMED`; then a malformed `ledger_id`, a
malformed `through`, `LOCK_DATE_TOO_LATE` and last the look-up of the ledger.

| Request field | |
| --- | --- |
| `ledger_id` | the ledger to lock |
| `through` | the last date to lock, as `YYYY-MM-DD`; at the latest yesterday in UTC |

The answer's `locked_through` is the date through which the ledger is now locked. It is `through`, or a later
date if an earlier lock already covered `through`, in which case nothing was written. So a lock has no key: after
`ABORTED` or an unknown outcome, send it again.

A lock waits for the appends in flight, and the appends that start meanwhile wait behind it and can be answered
`ABORTED`.

| The call | Status | Trailer | The caller |
| --- | --- | --- | --- |
| `through` is after yesterday in UTC (`LOCK_DATE_TOO_LATE`), answered before the ledger is looked up | `FAILED_PRECONDITION` | `magntre-refusal`, `magntre-latest-lock-date` | locks through that date, or waits: the latest date moves forward each UTC day |
| the tenant has no such ledger (`NO_SUCH_LEDGER`) | `NOT_FOUND` | `magntre-refusal` | fixes the request |
| the token also lists `AppendEntry` (`LOCK_TOKEN_ALSO_APPENDS`) | `PERMISSION_DENIED` | `magntre-refusal` | locks with another caller |
| the token has no certificate thumbprint (`LOCK_TOKEN_UNBOUND`) | `PERMISSION_DENIED` | `magntre-refusal` | locks with a caller that has a certificate |
| the ledger's configuration does not name the caller (`LOCK_CALLER_NOT_NAMED`) | `PERMISSION_DENIED` | `magntre-refusal` | has the operator name it |
| `ledger_id` or `through` is malformed | `INVALID_ARGUMENT` | | fixes the request |
| waited too long for a lock | `ABORTED` | | sends it again, waiting longer each time |

## Statuses

| Status | When | What the caller does |
|---|---|---|
| `INVALID_ARGUMENT` | a field is malformed, a rule of an entry is broken, or a page token cannot be used | fixes the request; see the method |
| `UNAUTHENTICATED` | the token is refused; `magntre-token-reason` says why | gets a new token |
| `PERMISSION_DENIED` | the token does not list the method or is restricted, its tenant is not a UUID as above, or it may not lock (see `LockPeriod`) | does not send it again |
| `NOT_FOUND` | the tenant has no ledger with `ledger_id`, also when another tenant has one, or the ledger has no account or entry that the request names. `magntre-refusal` says which, also from `CreateAccount` (`NO_SUCH_LEDGER`) | creates what is missing before sending it again; an entry that is not there cannot be, so fixes the request |
| `ALREADY_EXISTS` | the key has an account with another `balance_rule`, or an entry with other content | does not send it again as it is |
| `FAILED_PRECONDITION` | an append is refused by a lock or a balance rule, the entry to reverse is already reversed, a trial balance is too long, or a lock date is too late | see `AppendEntry`, `GetTrialBalance` and `LockPeriod` |
| `ABORTED` | it waited too long for another call, on the same key, account or ledger | sends it again, waiting longer each time |
| `RESOURCE_EXHAUSTED` | the message is over 64 KiB, or the ledger has too many calls at once | does not send a message that large again; otherwise sends it again, waiting longer each time |
| `UNAVAILABLE` | the ledger or its database cannot answer now | sends it again, waiting longer each time |
| `DEADLINE_EXCEEDED` | the ledger's own time limit stopped the work, or the caller's deadline passed | sends it again, waiting longer each time, a bounded number of times, then stops and tells a person |
| `OUT_OF_RANGE` | a total of a read is above the largest amount | does not send it again |
| `INTERNAL` | a fault in the ledger, which its log records | may send it again, and reports it |

Waits have a random part, so that callers do not return together. A call answered `RESOURCE_EXHAUSTED` did not
happen. After `ABORTED`, `UNAVAILABLE`, `INTERNAL`, `DEADLINE_EXCEEDED` or no answer at all, the call may or may not have
happened: sending the same key again is safe.

A lock refused with `LOCK_DATE_TOO_LATE` can be taken once the latest lock date has reached its `through`, as that
date moves forward each UTC day. No other `FAILED_PRECONDITION` is ended by time alone (see `LockPeriod`).

## Not in the contract yet

These can be added without breaking a caller:

- a way to read the limits that the operator has set;
- pages or checkpoints for `GetBalance` and `GetTrialBalance`;
- one call that reads many balances or entries.

## Another implementation

It registers the same scope names with the same methods, and answers as this page says. The core checks neither,
so the operator who installs one trusts it. There is no conformance kit yet, and a kit could not show how an
implementation stores its journal or keeps tenants apart.
