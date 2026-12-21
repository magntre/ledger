# 0011: The database rejects every update, delete and truncate of the journal

Status: accepted (2026-12-21), partly superseded by 0017 (the start-up check also expects the four triggers of the period lock, eleven in all)

## Context

ADR 0005 decided that the journal is append-only: the server role has no right to
change or remove an entry or a line, and triggers reject every update, delete and
truncate for any role. ADR 0009 built the tables and the three triggers that guard an
insert, and left these triggers, and the start-up check of them, to a later change. This
ADR records what that change built and what it cannot stop.

## Decision

### Triggers

- One function, `reject_journal_change`, always raises. It runs with the rights of the
  caller, pins `search_path` to `pg_catalog, public, pg_temp` and is not executable by
  `PUBLIC`, like the functions of ADR 0009.
- Each of `entries` and `lines` has two triggers that run it before the statement
  changes anything: `<table>_no_change` (before update or delete, for each row) and
  `<table>_no_truncate` (before truncate, for each statement). Postgres does not allow a
  truncate trigger per row, so a truncate needs a trigger of its own.
- The triggers fire for every role, the owner included, and for a table reached by
  `TRUNCATE ... CASCADE`, for example from `ledgers`.
- The error is `check_violation` (23514) with the constraint name
  `journal_is_append_only`. The message names the operation and the table and never a
  value, so a log or a response that repeats it leaks nothing.
- The server role still has `SELECT` and `INSERT` only, so it is refused by its rights
  before it reaches a trigger. The triggers are the second layer, for the roles that have
  the rights.
- A migration that has to change journal rows drops the trigger, makes the change and
  creates it again in the same transaction (ADR 0005).

### Start-up check

- The schema lock (ADR 0007) expects all seven journal triggers. For each of the four new
  ones it checks the same facts as for the other three: it exists, it is enabled, it has
  the shape built here (timing, events, row or statement, no `WHEN` condition, no column list on `UPDATE`) and it runs
  a function with the pinned body, security mode and `search_path`.
- The four are expected once the migration that creates them is applied. A database that
  has not applied it is refused earlier, as behind this build.

### What the database cannot stop

- The owner of the tables, which is the migration role, can drop or disable a trigger,
  replace the function, drop a table or change a column with `ALTER TABLE`, which rewrites
  the rows without running a row trigger. The check refuses a dropped, disabled or altered
  trigger, and a missing journal table, that it finds at the next start. A change that is
  undone before then is not seen. The check does not read rules either, so a rule that
  turns an update or a delete into nothing is not seen, as a further trigger is not
  (ADR 0009).
- A superuser can switch a session to `session_replication_role = replica`, which stops
  the triggers in the origin state, which is the state these are installed in. The check
  accepts a trigger in the origin or always state, and it does not read the setting.
- The check runs at start-up only, so a change made while the server runs shows at the
  next start. A DDL audit log, which would show it sooner, belongs to the operator
  document, which is not written yet, together with the restore rules in ADR 0009.

## Consequences

- An `UPDATE` that matches no row changes nothing, and so is not an error, because the
  row triggers never run.
- Inserts are not affected: the new triggers add no work to an append.

## Alternatives considered

- A rule that turns the statement into nothing: the caller would see success for a
  change that did not happen.
- Revoking rights and no triggers: the owner role and any role granted the rights could
  still change a stored entry, against ADR 0005.
- One trigger for all four events: a truncate trigger cannot be per row, and a row
  trigger cannot be per statement, so one definition cannot serve both.
- `ENABLE ALWAYS` triggers, which also fire under `session_replication_role = replica`:
  they would stop a logical restore that is done with the triggers off on purpose
  (ADR 0009). The operator document decides whether to switch to them.
