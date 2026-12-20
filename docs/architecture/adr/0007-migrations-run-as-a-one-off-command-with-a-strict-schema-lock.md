# 0007: Migrations run as a one-off command, and the server refuses a schema that does not match

Status: proposed

## Context

ADR 0005 left open how migrations run. Its server role owns nothing and cannot
change the schema, so something else has to. The project ships no deployment
pipeline: every operator runs the core with their own tooling, so the project ships
an executable and documents, not a procedure that another system carries out. The
core is one application (ADR 0005), and the server project is its only executable.

## Decision

### The migrate command

- Migrations are applied by a one-off `migrate` command of the same executable. The
  operator runs it once, with the credentials of the migration role, before the new
  version is started. It applies the pending migrations and exits.
- The server never applies migrations and never holds the migration credential. The
  command refuses to run as a superuser, as a role with the permission to bypass
  row-level security, to create roles or to stream replication, as a member of any of these, or as the
  server role or a role that reaches it through other roles. It also refuses a role
  that reaches the database host through the predefined roles
  `pg_execute_server_program`, `pg_read_server_files` or `pg_write_server_files`,
  a session whose login role differs from its current role (a `SET ROLE`), and a
  role of which the server role is a member, because the server could then act as
  it. It judges the role by its attributes and memberships, and knows the server
  role only by its fixed name below. It reads the role before it changes anything.
- The command does not create the database or the roles. The operator creates them
  first. A missing database or right is reported with the message Postgres gives.
- The credential is one connection string in the environment variable
  `MAGNTRE_MIGRATOR_CONNECTION`, which the server never reads. It is refused when
  it contains a password or a key passphrase, and the password comes from Npgsql's own mechanisms such
  as a password file (`PGPASSFILE`, or the default pgpass location), or a client certificate. TLS with
  certificate verification (`SSL Mode=VerifyFull`) is required unless the
  connection string sets another `SSL Mode`. The connection goes straight to
  Postgres, not through a transaction-mode pooler, because the advisory lock and
  the session limits belong to one session.
- Only one `migrate` runs at a time: the command takes a Postgres advisory lock
  on its session and stops at once, without waiting, when another run holds it.
- The command refuses a migration history that does not fit the executable: a
  migration it does not contain, for example after the wrong image was started, or
  a pending migration that sorts before an applied one. It does not report that
  there is nothing to apply.
- Each migration is applied on its own, with one log line before and after it. A
  failure reports the migration, the SQLSTATE and message of the error (never its
  detail, which can hold tenant values), the migrations still pending and the
  timeouts in force.
- The exit code is the contract with the operator's tooling, and changing it
  follows ADR 0006: 0 done or nothing to apply; 1 failed (a migration, the
  connection, or cancellation by an interrupt, SIGTERM or SIGHUP, which rolls back the
  migration in progress); 2 bad usage or configuration; 3 refused (the role, or a
  migration history that does not fit this build: ahead of it, or a pending migration
  that sorts before an applied one); 4 another `migrate` is running. A second
  signal ends the process at once with the system's signal status, which is outside
  this table.
- The code that applies the migrations and compares them with the database lives in
  the persistence project. The server project calls it.

### The schema lock

- The server refuses to start when the migrations recorded in the database differ
  from the migrations compiled into it, whether the database is behind or ahead. The
  message names both sets, and says to run `migrate` when the database is behind. A
  database with no migration history counts as behind.
- The check also confirms that row-level security is enabled and forced on every
  table and that every table has its policy. Once the journal tables exist it also
  confirms that their append-only and balance triggers are present and enabled.
  Switching row-level security off, dropping a policy or disabling one of those
  triggers outside the migrations is therefore caught the next time the server
  starts, and not before.
- The check runs at start-up only, together with the role check of ADR 0005.

### Upgrading and rolling back

- An upgrade is: stop the old instances, run `migrate`, start the new instances.
  A plugin that retries an append with the same external ID (ADR 0005) is answered
  correctly once the core is back. How a plugin recognises that the core is
  unavailable belongs to the plugin contract.
- The command does not check that the old instances are stopped. An old instance
  that is still running keeps serving until it restarts, and then refuses to start.
- There is no schema downgrade. Going back means fixing forward, or restoring the
  backup the operator took before running `migrate`. Taking it is the operator's
  job, and the command does not check for one.
- A restore discards the entries committed since the backup, and plugins already
  hold their IDs. A plugin that repeats an append with the same external ID gets the
  surviving entry back, or appends the lost one again under a new entry ID, so the
  operator has to tell plugins that stored entry IDs may no longer exist.

### Migration rules

- Each migration runs in one transaction. The session that applies them sets a
  lock timeout of 5 seconds and a statement timeout of one hour, which the
  environment variable `MAGNTRE_MIGRATOR_STATEMENT_TIMEOUT` (seconds) changes for a
  release whose migration needs longer.
- A run that fails leaves the migrations that finished applied and the failed one
  not applied. Running `migrate` again continues from there, and until it succeeds
  the server refuses to start.
- A statement that cannot run inside a transaction is allowed only when the release
  notes name it and say how to recover if it fails part-way.
- A migration changes the schema. It does not change tenant data. A change to
  journal data follows ADR 0006.

### Roles

- Two roles with fixed names, created by the operator before the first `migrate`:
  `magntre_migrator` and `magntre_server`.
- The migration role owns the tables. It does not have the permission to bypass
  row-level security, so its ordinary statements are subject to the forced policies,
  and schema changes are not subject to them. As the owner it can still alter a
  table, including switching row-level security off, so its credential belongs to
  the operator, is never given to the server, and is guarded like a superuser's.
- The server role owns nothing and has an explicit list of rights: what each
  feature needs, read access to the migration history table, never truncate, update
  or delete on the journal tables, and no right over the schema. Migrations grant
  these rights to the server role by name.

### Not decided here

- Backups, and how an operator takes and verifies one.
- Zero-downtime upgrades, and relaxing the lock when a release is compatible with
  the one before it (ADR 0006).
- A role that may read or change all tenants' rows, for jobs that cross tenants.

## Consequences

- An old instance that restarts after `migrate` refuses to start, so a release
  cannot be rolled out one instance at a time yet.
- Rolling back is a restore, with the cost written above.
- The executable carries the migration code, and the migration credential goes only
  to the one-off command.
- A migration cannot touch tenant rows, so the first release that has to will need
  its own decision. For the same reason neither role can back up tenant rows, and
  the backup decision includes the role that can.
- Every pull request that changes the schema adds a migration. Its tests must apply
  the migrations as the migration role, and a test must fail when the model has
  changes no migration covers.

## Alternatives considered

- The server applies its own migrations at start-up: it would need a connection that
  can change the schema, which undoes the second layer of ADR 0005, several
  instances starting together would race, and a failed migration would take the
  service down.
- A SQL script generated for each release and applied by the operator: it works with
  any tooling, and makes a second artifact to ship and test. A mode of the command
  that prints the script can be added when an operator needs one.
- A separate migration executable: a second executable, against ADR 0005's one
  application.
- A migration role that bypasses row-level security: schema changes do not need it,
  and without it a stray data statement from that role stays inside the policies.
- A lock that accepts a database ahead of the server: an old binary would run against
  a schema, policies and triggers it has never seen. ADR 0006 gives a rule under
  which that could be relaxed.
- No lock: a server started before `migrate` would fail at run time with errors
  instead of one clear refusal.
