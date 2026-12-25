# 0044: No running balance is stored

Status: accepted (2026-12-25)

## Context

A balance, a trial balance and the check of a balance rule are all sums over lines (ADR 0019, 0023, 0039).
ADR 0037 asks that stored running balances are measured and decided before 0.1. The expected installation is a
small business that runs its own.

PostgreSQL 19 with default settings ran in Docker, in a virtual machine with 12 CPUs and 12.5 GB shared with
other work: load average 5 to 23 while measuring. Each operation was repeated for about ten seconds. Each ledger had 200 accounts and two lines to an entry, with
posting dates spread over ten years. One account had about 30% of all lines and the median account about
0.13%. The stores and the database roles were the server's own. Times are in milliseconds, median with the 90th
percentile in brackets, after `VACUUM`.

| Lines in the ledger | 10,000 | 100,000 | 1,000,000 | 3,000,000 |
|---|---|---|---|---|
| Lines of the busiest account | 3,000 | 30,000 | 300,000 | 900,000 |
| Balance, busiest account | 4 (6) | 24 (32) | 91 (108) | 290 (297) |
| Balance, busiest account, 8 callers | 6 (8) | 18 (25) | 173 (196) | 950 (1454) |
| Balance, small account | 3 (3) | 6 (11) | 5 (8) | 3 (4) |
| Trial balance | 10 (14) | 113 (189) | 457 (687) | 984 (1102) |
| First page of an account's lines, 1,000 | 11 (15) | 16 (23) | 11 (15) | 16 (22) |
| Append, no balance rule | 9 (12) | 12 (17) | 6 (8) | 11 (19) |
| Append, no balance rule, 8 callers | 11 (17) | 11 (18) | 9 (13) | 14 (28) |
| Payment from a ruled account that is the busiest | 15 (19) | 32 (46) | 144 (208) | 491 (725) |
| The same, 8 callers on the account | 92 (127) | 163 (217) | 667 (744) | 2242 (2460), some busy |
| Entry lowering 100 ruled accounts | 62 (84) | 145 (198) | 561 (719) | 1565 (1977) |
| The same, 8 callers | 543 (760) | 1142 (1252) | 2514 (2746), some busy | 3073 (3584), most busy |

A repeat of the 1,000,000 line run gave 82 ms for the balance of the busiest account, 304 ms for the trial
balance and 821 ms for the eight payments. Before the first `VACUUM` after a bulk load, the balance of that
account took 172 to 296 ms. Some entries lowering 100 ruled accounts were already busy at 1,000,000 lines, and
17 of 40 payments from the busiest account were busy at 3,000,000.

## Decision

- No running balance, checkpoint or balance table is stored. A balance stays a sum of lines.
- This answers what ADR 0037 asked for before 0.1. The checkpoints that ADR 0019, 0023 and 0039 name wait until
  an installation meets one of these:
  - a balance or a trial balance takes its caller more than about a second;
  - payments from an account with a balance rule, such as a wallet, are answered as busy or are too slow for
    their caller;
  - an entry that lowers many accounts with a balance rule is answered as busy.
- What is added then is derived from the lines, which stay the only record (ADR 0019).

## Consequences

- An append without a balance rule does not get slower as the ledger grows. Books of account use no balance
  rule.
- At 300,000 lines and more, a balance cost about 0.3 ms for each 1,000 lines of its account, and a trial
  balance 0.3 to 0.5 ms for each 1,000 lines of its ledger. Smaller ledgers answered in under 0.2 s. On the
  measured machine a balance reached a second with eight callers on an account of 900,000 lines, and a trial
  balance on a ledger of 3,000,000. A business posting 25,000 lines a year has 250,000 after ten years.
- A payment from a ruled account costs more the more lines the account has, and payments from one account wait
  for each other. With eight callers on the account it took about 47 payments a second at 30,000 lines, 10 to
  12 at 300,000 and 2 at 900,000, where a wait over the lock timeout was often answered as busy (ADR 0023). A
  wallet with a long history and many payments at once is what this serves worst.
- History imported into a ruled account loads more slowly as it grows.
- A table of balances can be added within a major version and filled from the lines, since it only adds to the
  schema (ADR 0006).

## Alternatives considered

- A balance row per account and currency, updated by each append: every append to one account would wait for
  that row, also where no rule asks for it.
- An insert-only table of running balances: a second copy of every balance to keep and to check, and an entry
  dated in the past changes all that follow it, which is the normal case when history is imported.
- Checkpoints at the period lock (ADR 0019) now: they help only the dates before a lock, and only ledgers that
  lock.
