# 0036: Each row records the caller that created it

Status: accepted (2026-12-24)

## Context

Plugins of a tenant share its ledgers, and their keys. A verified token names the plugin or client that calls, and
nothing stored it. The ledger logs no successful write, so after a leaked credential or a wrong entry nothing said
which rows a caller had written. A prefix on a key is a convention that nobody enforces.

Entries are append-only (ADR 0011) and a lock cannot be taken back (ADR 0017), so a row that is written without
the caller never gets it. Appends are the next method to be served.

## Decision

- `ledgers`, `accounts`, `entries` and `ledger_locks` have a `created_by` column: the token's `sub`, the name the
  platform core's configuration gives the caller. A line belongs to its entry.
- The column is required and has no default. The database checks that it is 1 to 128 visible ASCII characters,
  the token's own rule.
- The stores are made with the caller, as a `CallerName`, and no method that writes takes it. The server takes it
  from the verified token, never from a field of a request.
- A repeat by another caller is still a repeat (ADR 0010, ADR 0012, ADR 0013), and the row keeps its first
  caller. The caller is never part of the comparison, so a plugin that was renamed can still resend.
- No response of the contract carries it. A method that returns it is a decision of its own, because it would show
  one plugin of a tenant the names of the others.
- It has no index. What a caller wrote is asked rarely, after something went wrong.

## Consequences

- The name is in the books for good. It names a program: the operator never names a caller after a person, and
  never gives the name of a removed caller to another program. The ledger cannot check either.
- It names the plugin, not the person who used it. A plugin keeps that itself, joined by the entry's external ID.
- It is what the server wrote. It is no proof against someone who holds the server's database role.
- The migration fails on a database that already holds rows. Nothing is released, so such a database is made
  again.

## Alternatives considered

- Recording nothing: what a leaked credential wrote could never be told apart.
- A log line for each successful write: kept only as long as the log, it can be lost after the commit, and it adds
  a line for each append.
- An audit log in a table of its own: a second insert for each write, and a row can be written without its record.
- A number on each row and a table that maps it to the name, so that a name can be erased: a second registry of
  plugins beside the platform core's, for a name that is a program's.
- The token's identifier or certificate thumbprint as well: the first ties a row to a token only while the
  platform core's log is kept, the second changes when a certificate is renewed and not every caller has one.
- Refusing a key that does not start with the caller's name: a name may hold characters that a key may not, and
  plugins could no longer share a key.
