# Resource needs

Measured in containers on one machine with an Intel i7-10700K (x86-64): the ledger held to one CPU,
PostgreSQL 19 with its default settings and no limit, and callers that use secrets and reuse their
tokens. 32 calls were in flight over 2 connections, spread over four tenants, for 15 to 45 seconds a
run. Each entry appended had two lines, and no account had a balance rule. The machine was also doing
other work. Take the figures as sizes, not as promises.

| Ledger | |
|---|---|
| Image | about 140 MB, 60 MB compressed |
| Memory, just started | about 50 MiB |
| Memory, 256 idle caller connections | about 120 MiB |
| Memory, under load with about 250 idle caller connections | at most 161 MiB |
| CPU for one `AppendEntry` | 2.5 to 3 ms, up to 7 ms just after a start |
| `AppendEntry` a second, with no other calls | 300 to 390, about half that just after a start |
| CPU for one `GetBalance` | 1.8 to 2.7 ms |
| `GetBalance` a second, with no other calls, accounts of about 40 lines | 330 to 550 |

Give the ledger at least 256 MiB of memory and one CPU. With a limit of 128 MiB it was killed for lack
of memory under load with about 250 idle connections. `serve` accepts at most 256 caller
connections at once, so more than were measured cannot be open.

| PostgreSQL, serving that load | |
|---|---|
| CPU for one `AppendEntry` | 4 to 5 ms |
| CPU for one `GetBalance` | 1.5 to 2 ms, about 4 ms on an account with 5,000 lines |
| Memory | at most about 300 MiB |
| Database connections from the ledger | 32, one for each call in flight |

PostgreSQL needs one to two CPUs to keep up with one CPU of ledger. No running balance is stored, so a
balance costs more the more lines its account has. An earlier measurement with larger histories found
about 0.3 ms for each 1,000 lines: 90 ms for a balance on an account of 300,000 lines, and about a
second on one of 900,000 with 8 callers at once.

By default at most 40 calls run at once, 20 of one caller (the token's `sub`) and 10 of one tenant, which all
plugins of the tenant share. That is more than the 32 measured. The ledger opens at most 50 database connections
(`MAGNTRE_MAX_DATABASE_CONNECTIONS`). Let PostgreSQL accept that many for each ledger process that runs.
`serve --help` describes the limits.

| Disk | |
|---|---|
| An empty migrated database | about 9 MB |
| One account | about 360 bytes |
| One entry of two lines, with its indexes | about 1,200 bytes |
| Write-ahead log for one `AppendEntry` | about 3 KB |

The figures for one account and one entry were measured with external IDs of 36 characters, over
200,000 entries. So 10 entries a second are about 1 GB a day of tables and indexes, and about 2.6 GB a
day of write-ahead log. Appending without
pause at 300 a second they are about 30 GB and 80 GB a day. Nothing in the journal is ever removed.
How long that log is kept is a setting of PostgreSQL and of
[the backups](backup-restore.md).

The ledger writes no file, and a successful `AppendEntry` or `GetBalance` writes no line to its log.

Not measured: caller certificates, the cost of a new connection, balance rules, entries of more than
two lines and the other calls.
