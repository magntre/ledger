# 0023: An account can refuse a balance below zero

Status: accepted (2026-12-22)

## Context

The core is meant to back any ledger, not only books of account (ADR 0020): a customer's wallet, a
points balance, a holding of a token. Such an account must never go below zero. The core accepts
any balanced entry (ADR 0004), whatever it does to an account's balance.

A plugin cannot keep the rule itself. It can read a balance (ADR 0019) and then append, but two
appends that run at the same time both read the old balance, both pass, and the wallet ends below
zero. The check has to run in the append's transaction, serialised against the other appends on the
same account, which only the core can do. It is a rule of the append, as the period lock is (ADR
0017), and adds nothing to the list of what the core does.

An account has had no attributes (ADR 0012), and the server role can only read and insert
accounts, so an attribute set at create cannot change.

## Decision

- An account has a balance rule, `BalanceRule`, stored in `accounts.balance_rule`:
  - `None`: any balance, as before. Books of account use it for every account.
  - `CreditsCoverDebits`: in each currency, the account's credits are never less than its debits,
    as for a wallet or a points balance that the ledger owes.
  - `DebitsCoverCredits`: in each currency, its debits are never less than its credits, as for a
    holding of an asset.
  The rule names a side, not a kind of account, because the core has no account types.
- The rule is chosen at create and never changes. The type has no zero value, and a create without
  a defined rule is refused before any database work, so a forgotten field is an error and not an
  account without a limit. The column cannot be null and has no default, and its check is built
  from the type's values.
- A repeat create with the same key and the same rule is a repeat. With another rule it is
  `AccountConflict`, which names the stored account and writes nothing, as ADR 0012 said a repeat
  with different attributes would need.
- The rule holds on every date. After an entry, the balance (ADR 0019) of the account on the entry's
  posting date, and on every later date that has lines, is not below zero in any currency the entry
  moves toward zero. A back-dated debit that would make an earlier balance of a wallet negative is
  refused even when the total stays positive, so a balance read never shows such an account below
  zero.
- The database is the only place that checks, and the code translates its refusal, as for the period
  lock (ADR 0017). A constraint trigger on `entries`, deferred to the commit like the one that checks
  balance (ADR 0009), runs once per entry:
  - One query joins the entry's lines to their accounts and keeps the accounts with a rule on which
    the entry has a line on the side that lowers the balance. An entry that only adds to a limited
    account, or touches no limited account, takes no lock and sums nothing.
  - It locks those accounts in the order of their IDs, with an exclusive transaction-level advisory
    lock on a hash of the tenant, ledger and account IDs
    (`hashtextextended('magntre.account-balance:' || ...)`). One fixed order means two transfers in
    opposite directions between the same accounts cannot deadlock.
  - It then sums the lines of each account in each such currency by posting date, through the index
    of ADR 0019, in `numeric`, which cannot overflow, and raises a check violation named
    `account_not_overdrawn`, with the account and the currency in its message, at the first
    balance below zero.
  - It refuses to run in an isolation level other than `READ COMMITTED`, like the period-lock
    trigger, because the sum after the lock must see every append that committed before it.
- `AppendResult` gets `Overdrawn`, which carries the account and the currency and never an amount.
  It is not a fault in the request: nothing is stored, and the same entry under the same key can be
  sent again after the account has been credited. The check runs in the commit, so the refusal and a
  lock timeout there are translated from the commit as well: the timeout is `Busy`, as at the insert.
  A refusal is logged with the tenant and the ledger only.
- A repeat of a stored entry is answered from it before any insert (ADR 0010), so a repeat is never
  refused, even when applying it again would take the account below zero.
- The start-up check (ADR 0007) pins the new trigger and the hash of its function.

## Consequences

- Each append that lowers a limited account sums that account's history by date, serialised on
  the account's lock. ADR 0021 measured about 187 ms for one total over a million lines, once, on a
  local machine. The check reads the same lines and keeps a running sum by date, so on that
  measure an account of that size takes about five such appends a second; the rest wait and then
  answer busy.
  Deposits do not wait. A stored running balance or a checkpoint removes the cost and is planned separately.
- The sum is a second definition of a balance beside the balance read. A change to what a balance
  means changes both.
- A credit booked by mistake to a wallet that has since been spent cannot be reversed against the
  wallet. The correction goes to another account, such as a receivable, which is the rule working.
- An append that lowers a limited account holds the ledger's shared lock (ADR 0017) while it waits
  for the account's lock at commit. The lock command takes only the ledger's lock, so no cycle
  forms, but new appends can queue behind a waiting lock command, as before.
- The migration adds `balance_rule` with no default, so it fails on a database that already holds
  accounts, as ADR 0012's did. The core has no deployment, and the rules of ADR 0006 start at the
  0.1 release.
- A caller that sends a key it did not create learns from a repeat or a conflict whether the
  account has the rule it sent, and so, by trying each value, which rule it has. The answer still carries only the account ID (ADR 0012), and plugins that share a
  ledger share its keys until credentials decide otherwise.
- The owner role can still change an account's row, rule included; nothing protects `accounts`
  from it (ADR 0012).
- A limit other than zero, such as a credit line or a reserve, is not built. It can be added as
  another value of the rule.
- ADR 0004's rejections name no account. `Overdrawn` does, because it is not a rejection of the
  entry's shape: without the account, a transfer between two limited accounts cannot tell which
  one refused, and the ID is one the caller sent.
- ADR 0012 is partly superseded: an account has an attribute, and a repeat with another rule is a
  conflict.

## Alternatives considered

- The plugin checks before it appends: two appends pass at the same time.
- A check in the code with sorted locks: a writer that does not go through the code is not checked,
  and the journal's other rules hold for every writer.
- A trigger per line on `lines`: it fires in the order the caller sent the lines, so two opposite
  transfers lock in opposite orders and deadlock, and it runs once per line.
- The ledger's exclusive lock instead of one per account: a ledger of wallets would serialise every
  debit in it.
- A row lock on the account: needs the right to update `accounts`.
- The total only, not every date: cheaper to state, but a back-dated debit then makes a past balance
  of a wallet negative.
- An account type with a normal side: brings bookkeeping types into a core meant for any ledger.
- A rule that can be set later, in an append-only table: an account already below zero would then
  refuse every debit, and the rule's history becomes part of the books.
- An insert-only table of running balances: a second copy of every balance; left to the planned
  checkpoints.
