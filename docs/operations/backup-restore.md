# Backup and restore

Everything the ledger stores is in its PostgreSQL database. The ledger makes no backup and checks for
none: taking one, and proving that it restores, is the operator's job.

A journal is never edited, so a restore is the only way back, and it discards everything written after the
backup. [After a restore](#after-a-restore) is what that costs and what the callers then have to do.

## What to keep

- The database, taken as below.
- The files and environment files of `serve` and `migrate`: certificates, keys, the core's secret and the
  password files.
- PostgreSQL's configuration, such as `postgresql.conf` and `pg_hba.conf`.
- The commit of the image that runs. A restored database fits the build whose migrations it has.

A backup holds every tenant's records, and a dump's roles file the password hashes. Encrypt all of it, limit who
reads it, and keep a copy off the server.

## Take a backup

Copy the whole PostgreSQL server, as its superuser:

```sh
pg_basebackup -D <folder> -X stream
pg_verifybackup <folder>
```

Run from another machine, `pg_basebackup` also needs a role that may replicate and a `replication` line in
`pg_hba.conf`.

`serve` can keep running while the copy is taken. The one backup taken with it stopped is that of an upgrade,
which `migrate --help` puts after stopping the old instances. Archiving the write-ahead log as well lets a restore reach a later point than the
last copy, so less is lost. PostgreSQL's own documentation covers that.

A dump is a useful second copy, for example to move to another server:

```sh
pg_dumpall --globals-only -f roles.sql
pg_dump -d ledger -Fc -f ledger.dump
```

Run both as the superuser. Row-level security is forced on the ledger's tables, so `pg_dump` as one of the
ledger's roles stops with an error. `roles.sql` holds the roles, which a dump of one database leaves out.

To have something to compare a restored database with, run this as the superuser while the callers are stopped,
and keep the result with a backup taken at the same time.

```sql
SELECT ledger_id, currency, count(*),
       sum(amount) FILTER (WHERE side = 1) AS debits,
       sum(amount) FILTER (WHERE side = 2) AS credits
FROM lines GROUP BY 1, 2 ORDER BY 1, 2;
```

## Restore

Stop the callers and every instance of `serve` first.

If another program on the same PostgreSQL server calls the ledger, restore the whole server to one point,
never the ledger's database alone or everything but it.

From a copy of the server: stop PostgreSQL, put the copy in place of its data directory, with the same
owner and permissions, and start the same major version.

From a dump, on a new server with TLS and `pg_hba.conf` as [PostgreSQL authentication](postgres-setup.md)
describes, and without creating the roles or the database, which these commands do:

```sh
psql -d postgres -f roles.sql
pg_restore -d postgres --create --exit-on-error ledger.dump
```

`psql` reports that the superuser's role already exists, which is expected. Restore the dump whole: its data
goes in before the triggers are created. A restore of the data alone, into tables that exist, is refused by
them.

A restore from a dump has one weakness that a copy of the server does not. The new server's transaction
counter is behind the numbers stored with the entries, so someone who holds the server role's credentials and
runs transactions until the counter reaches an entry's number could add lines to that entry. Prefer the copy
of the server.

If the reason for the restore is a break-in, replace the passwords, the core's secret and the certificates: a
backup brings the old ones back.

Then, before `serve` starts:

```sh
docker run --rm --read-only --env-file ledger.env -v "$PWD/pki:/pki:ro" magntre-ledger:<commit> check
```

`check` confirms the role, the migrations and row-level security. It does not read the records. Run the query
above: in every row `debits` equals `credits`, and with a saved result, the rows match it.

A backup that was never restored is not known to work. Restore one now and then on a server that no caller
can reach, and run `check` and the query there. Never serve a restored copy beside the original: the two
take different entries and cannot be merged.

## After a restore

Everything written after the backup is gone: ledgers, accounts, entries and period locks. The callers still
hold the answers they got, so tell whoever runs each of them when the backup started. A total or a `final`
answer read since then may no longer hold, so they read it again afterwards. Callers do this, in
this order, with no new work of their own until it is done. Sending more than was lost does no harm, since what
survived answers as before, so a caller that is unsure starts earlier.

1. Send every `CreateLedger` and then every `CreateAccount` that was answered with an ID after the backup
   started, or not answered at all, with the same key and the same `balance_rule`. A ledger or account that was
   lost is made again **with a new ID**. Store it in place of the old one, and give both IDs to every other
   caller that uses it, the ones that lock periods included.
2. Only after every caller has done step 1, send every such `AppendEntry` again, with the same key, posting date and lines in the same order, using the
   new ledger and account IDs where step 1 gave some, their own or another caller's. Send them in the order they were first answered. An
   entry that survived answers its old `entry_id` and appends nothing. A lost one is appended with a
   **new `entry_id`**. Store that.
3. If an append is refused with `OVERDRAWN`, send the other lost appends and then send it again. If it is still
   refused when nothing else is left, something is missing: stop and find out what.
4. The callers that lock periods send their latest `LockPeriod` for each ledger again, with the
   new ledger ID where step 1 gave one. Do this only after every
   caller has sent its appends: a lock set first refuses the lost entries dated in the locked period.

A caller must never give a new key to something it sent before: the ledger would take it as a second entry.
What no caller can send again is lost.
[The contract](https://github.com/magntre/ledger/blob/main/docs/plugins/README.md) asks every caller to keep its keys
and their content for as long as your backups go back, so tell whoever runs each caller how long that is.

A caller restored to an earlier point than the ledger no longer knows keys that the ledger holds, and a
caller that chooses its keys at random would append the same thing twice. That is why both are restored to
one point.

The restored ledger's reads answer `locked_through` as it was at the backup. A later lock is known only to the
program that locked, or to the old database. If that can still be read, this gives its locks, run as the
superuser:

```sql
SELECT ledger_id, max(through_date) FROM ledger_locks GROUP BY ledger_id;
```
