# Domain

What the ledger is and the rules it enforces. Only decided rules are written
here. `AGENTS.md` has the short version of what is and is not the ledger's.

## Money

Money is an `Int128` amount of minor units plus a currency code. Never `float`,
`double` or `decimal` (ADR 0021).

- An amount is never negative. Direction is a debit or credit side (ADR 0003,
  ADR 0004).
- Money always has a currency: the constructor rejects a null one. Money is a
  class, so a missing Money is a null, which nullable checks flag, never a
  Money without a currency.
- Adding amounts in different currencies fails, and so does a sum that does not
  fit in an `Int128`. Nothing converts or wraps.
- `Add` is the only operation for now. The others are added when something
  needs them.

## Journal entry

The rules below are enforced in code. The database enforces the ones about lines,
amounts, sides and balance as well, and not the line limit (ADR 0005, ADR 0009). The
balance rule of an account is enforced by the database alone (ADR 0023).

- An entry is a list of lines. A line has an account, a `Money` and a side, debit
  or credit. A line has no text.
- An entry is rejected if it has no lines, has more lines than
  `EntrySettings.MaxLines` (default 1,000), has a line with a zero amount, does
  not balance, or has a total that does not fit in an `Int128`.
- It balances when, in every currency separately, the debits equal the credits.
  One entry may use several currencies, but amounts are never compared or
  converted across currencies.
- A side other than debit or credit, including the unset value, is rejected. An
  account ID is never the empty UUID.
- An entry has an external ID (ADR 0005) and a posting date: a calendar date that the
  caller chooses and the ledger stores as given, never the unset date (ADR 0009).
- An external ID is 1 to 128 characters from ASCII letters, digits and `- _ . : /`,
  stored as sent and compared byte for byte, so case matters (ADR 0005, ADR 0022).
  Plugins that share a ledger share its entry keys, so each plugin prefixes its own, also
  when a key is built from public data such as a transaction hash.
- An append is idempotent on its external ID within a ledger (ADR 0005, ADR 0010).
  The same external ID with the same content, posting date included and the lines in the
  order first sent, returns the stored entry as a repeat. With other content it is a conflict that names the stored
  entry. Neither writes anything. An append that waits too long for a lock gives up,
  writes nothing and says it is busy. An entry whose posting date is on or before the ledger's locked-through date is
  refused, with that date (see Period lock), unless it repeats an entry that is already stored. A new entry
  that names a ledger the tenant does not have, or an account the ledger does not have, is answered as no such
  ledger or no such account, without saying which account. Nothing is stored, so the caller can send the entry
  again under the same external ID once it names a ledger and accounts that exist. A caller that is told it is busy, or that does not
  know the outcome, resends the same content under the same external ID.
- The entry keeps its own copy of the lines and cannot be changed after it is
  built.
- Each stored line carries the posting date of its entry. The database copies it when the line is
  inserted and ignores any date sent with the line, so the two cannot differ (ADR 0018).
- A rejection carries a reason from a fixed list, and the currency where one
  applies. It never carries an amount or an account. See ADR 0004.
- An entry that takes an account with a balance rule below zero is refused as `Overdrawn`, with
  the account and the currency, never the amount (ADR 0023). It is an answer of the store, like
  a locked period, and not a rejection of the entry's shape, so it names the account. When several
  accounts would go below zero, it names the first in the order of their IDs, and another can
  follow once that one is credited. It counts on the entry's posting date
  and on every later date that has lines, so a back-dated debit is refused when it would leave any
  of those balances below zero. Nothing is stored, the refusal is not a fault in the request, and
  the same entry can be sent again under the same key once the account has been credited enough
  on or before the entry's posting date. A
  repeat of a stored entry is answered from it and never refused. Entries that lower such an
  account wait for each other, so an account that is debited all the time can make them answer
  busy; entries that only add to it do not wait.

## Tenant and ledger

- A tenant ID and a ledger ID are never the empty UUID. A ledger has an ID that the ledger
  mints (a v4 UUID), its tenant, the key it was created with and the time it was created,
  and nothing else yet: no name, since the ledger holds no personal data. The ledger does not
  store tenants; it only sees the tenant ID that its host passes in. The host takes it only from a
  verified token that the platform core minted, never from a field of a request, and verifying and
  looking up credentials is the platform core's work (ADR 0005, ADR 0024). The server is that host,
  and takes a tenant only as a UUID in lower case (ADR 0033).
- A create carries a key, an external ID in the format of an entry's, unique per tenant.
  The same key in the same tenant returns the stored ledger's ID as a repeat and creates
  nothing. The same key in another tenant is a new ledger. A create that waits too long
  for a lock gives up, writes nothing and says it is busy. A caller that is told it is
  busy, or that does not know the outcome, resends the same key, because a new key is a new
  ledger. It keeps the key for as long as the backups go back (ADR 0043). The answer never carries the time
  the ledger was created (ADR 0013).
- A key is permanent, and all plugins of a tenant share its key space: a plugin that
  sends another plugin's key is told that plugin's ledger ID. Until credentials decide
  this, each plugin prefixes its own keys, for example `billing:main`. A key can carry
  personal data if a plugin puts it there, so a plugin should use opaque keys.
- The ledger table is keyed by tenant and ledger together, and its rows are
  visible to a transaction only when the tenant setting names their tenant. The
  database raises when the setting is missing, so a forgotten setting is an
  error and never an empty result for a table that holds rows (ADR 0008).

## Period lock

- A ledger has a locked-through date, an inclusive calendar date, and no lock until one is
  made. An entry with a posting date on or before it is refused as `PeriodLocked`, which carries the
  date, so the caller can choose a later one. Nothing is stored (ADR 0017).
  A refusal is permanent for that date: resending the same entry gets the same answer until the
  caller sends a date after the locked one, and nothing was stored, so the same key can be used.
- The lock only moves forward and is never reopened: a correction to a locked period is a new entry
  dated in an open one. An entry that reverses another in full can name it, once for each reversed entry
  (ADR 0046).
- A lock is made with a date, and a date on or before the current lock writes nothing and is answered
  as already locked, with the current date, and a ledger the tenant does not have is answered as no
  such ledger. A lock has no key, and is safe to resend after a busy answer or an unknown outcome,
  because a second one is answered as already locked. A date after yesterday (UTC) is refused,
  with the latest date allowed, because a lock cannot be taken back. The latest date moves forward by
  one each UTC day, so a refused date can be locked later. The date is
  checked before the ledger is looked up. A lock waits for the appends in flight and gives up as busy, like an append.
  While it waits, the appends that start after it wait behind it, and can give up as busy too.
  The caller can read the current date; a ledger with no lock and a ledger the tenant does not have
  both read as no date.
- The database refuses the entry, so the rule holds for any writer. Locks are rows of an append-only
  table that the server role may only read and insert, and a row that is not later than the current
  lock is refused. Which caller may lock is decided by the platform core's policy and carried in the
  token's list of methods (ADR 0024). A caller granted `ledger.lock` can lock any ledger of its tenant, and it
  must not be granted to a caller that also posts entries. The ledger refuses a lock whose token also lists an
  append, or has no certificate thumbprint (ADR 0024, ADR 0042). It also locks only for a caller that the
  operator names in the ledger's configuration, and with none named nobody can lock (ADR 0042).

## Who created a row

- A ledger, an account, an entry and a lock each record the name of the caller that created it, which the host
  takes from the verified token (ADR 0036). It is required, 1 to 128 visible ASCII characters, and never changes.
- The name is a plugin's or a machine client's, never an end user's. A plugin keeps who used it, itself.
- A repeat by another caller is still a repeat, and the row keeps its first caller.

## Balance

- The balance of one account on a date is the debit total and the credit total of its lines with a
  posting date on or before that date, for each currency that has lines, ordered by the bytes of the
  currency code, so `TOKN-NET2` comes before `TOKN.NET1` and that before `TOKN1`. It is cumulative,
  has no start date and carries no entry, external ID or account name (ADR 0019).
- While its trigger is on, the balance of an account with a balance rule is never below zero on
  its protected side, on any date, in any currency (ADR 0023). The start-up check refuses a
  database whose trigger is off or changed (ADR 0007).
- Both totals come from one statement. A total that does not fit in an `Int128` is answered as too
  large, with its currency, and never wrapped; the answer then holds no totals at all, not even those of
  the other currencies; an earlier date may fit. Net is debits less credits.
- The date is a calendar date in the same sense as a posting date: the ledger never compares it with the
  clock, so a caller asks with the calendar it posts in (ADR 0009).
- The answer carries the ledger's locked-through date, and is final when the date asked for is on or
  before it. An account the ledger does not have is answered as no such account, and an account with
  no lines gives an empty list. A read that waits or runs too long gives up as busy, writes nothing and is
  safe to resend after a pause, as often as the caller likes.

## Account

- An account belongs to one ledger. It has an ID that the ledger mints (a v4 UUID), the
  key it was created with, its balance rule and the time it was created, and nothing else
  yet: no name, type, currency or parent (ADR 0012).
- A create carries a key, an external ID in the format of an entry's, unique per ledger,
  and a balance rule. The same key and rule in the same ledger returns the stored account's
  ID as a repeat and creates nothing. The same key with another rule is a conflict that
  names the stored account, and creates nothing either. Resending does not resolve it: the
  stored account keeps the rule it was created with, so a caller that needs another rule
  creates another account under a new key. A caller that sends a key it did not create
  learns from a repeat or a conflict whether the account has the rule it sent. The same key
  in another ledger, or another tenant, is a new account.
  A ledger that the tenant does not have gives `NoSuchLedger`, and a create that waits too
  long for a lock gives up, writes nothing and says it is busy. A caller that is told it is
  busy, or that does not know the outcome, resends the same key. The answer never carries
  the time the account was created.
- A key is permanent, and plugins that share a ledger share its key space. It can carry
  personal data if a plugin puts it there, so a plugin should use opaque keys.
- The balance rule is chosen at create and the server role cannot change it (ADR 0023).
  `None` allows any balance, as books of account need. `CreditsCoverDebits` keeps the
  account's credits at or above its debits in each currency, as for a wallet or points the
  ledger owes, and `DebitsCoverCredits` keeps its debits at or above its credits, as for a
  holding of an asset. The database refuses an entry that breaks the rule (see Journal
  entry). There is no default: a create without a rule is refused.
- The server role can create and read accounts but not change or remove one. Nothing
  else protects an account from the table owner (ADR 0012).

## Stored journal data

The journal is stored in `entries` and `lines`, and accounts in `accounts`. Each
table is keyed by tenant, then ledger (ADR 0009).

The journal is append-only: while its triggers are on, the database rejects every update,
delete and truncate of `entries` and `lines`, whichever role runs it, and the server role has
no right to attempt one. The table owner can still turn the triggers off, which the start-up
check refuses at the next start if they are still off (ADR 0011).

From the 0.1 release (ADR 0006):

- Stored journal data is not edited. A retype, a rewrite or a drop needs its own
  ADR and is allowed only in a major version (from 1.0 the first version number
  changes, before 1.0 the second). It may change how a value is stored, never
  change or lose the value.
- A booked fact is a stored value that an entry or a line records, or that the
  comparison between a repeat and a conflict reads. A corrected value is posted as
  new entries that reverse the old ones, and such an entry can name the one it reverses
  (ADR 0046). A drop is allowed only for something that is not a
  booked fact.

## Currency code

- A currency code names any asset a ledger counts in, a currency or a token. It is
  1 to 16 characters: uppercase ASCII letters and digits, starting with a letter,
  with a single `.`, `-` or `_` allowed between two of them (`USD`, `TOKN`,
  `TOKN.NET1`). The `CurrencyCode` type checks only this shape, and the database
  checks the same. Parsing is strict: lowercase is rejected and nothing is
  trimmed (ADR 0020).
- The ledger treats a code as opaque and never reads a network or an issuer out of
  it. A token issued on two networks should get two codes, since the journal
  cannot tell apart two assets that share one.
- Which codes a ledger accepts is a rule of the ledger, to be decided and
  enforced there. The type does not check a list of currencies, so a ledger can
  be tightened later without changing what callers send.
- The ledger stores minor units and does not know how many decimal places a
  currency has. Turning an amount into minor units is the caller's job, and
  every caller that posts a code must use the same number of decimals for it.
