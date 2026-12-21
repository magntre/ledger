# 0016: The core refuses a database connection that does not check the server

Status: accepted (2026-12-21)

## Context

ADR 0007 made `SSL Mode=VerifyFull` the default for the migration and server connection strings
and let a string set another `SSL Mode`. ADR 0015 left open whether the core should refuse the
weaker values. The operator guide tells operators to leave `SSL Mode` out, but nothing stops a
string with `SSL Mode=Disable`, `Prefer` or `Require` from running, and none of them says so. The
two roles hold the data of every tenant, so a connection that can be impersonated or read is the
cheapest attack on them. The development flow, though, runs against a plain Postgres container
without a certificate.

## Decision

- `migrate` and `check` refuse a connection string whose `SSL Mode`, after the default is applied,
  is anything but `VerifyFull`. Only `VerifyFull` is documented to check both the certificate and the
  host name: `VerifyCA` leaves out the host name, and the modes below it do not verify the server. The refusal exits 2 (bad
  configuration) and says what to set: leave `SSL Mode` out or use `VerifyFull`, and add
  `Root Certificate=<file>` when the certificate authority is private.
- One environment variable, `MAGNTRE_INSECURE_DATABASE_CONNECTION`, switches the refusal off for
  both commands. Exactly `1` turns it on, unset or blank is off, and any other value is refused so
  that a value meant to switch it off cannot switch it on. When it is on and the string does not
  check the server, the command prints one warning line to standard error before it connects. It is
  an environment variable and not a connection-string setting, so a copied string cannot switch the
  check off. The development guide and the tests use it.
- The variable is read once, by the command line, and handed to the parsers as a value. The
  persistence layer never reads the process environment.
- The guide on the site says that the core refuses weaker settings and does not describe the
  variable. The help is its reference (ADR 0014, ADR 0015).
- `Trust Server Certificate` is not refused: Npgsql 11 ignores it. No other connection-string key
  turns the certificate and host name check off, and Npgsql 11 reads no environment variable that
  sets the mode.

## Consequences

- A string that sets a weaker `SSL Mode` stops working at the next `migrate` or `check`. Nothing is
  released yet, so no installation is affected.
- `check` is the server's start-up check and honours the variable, so an operator who exports it in
  a production environment, with a string that does not check the server, gets a warning on every
  start and nothing else. The server host, when
  there is one, decides whether to ignore it.
- A new Npgsql version that adds a key which skips the check needs a new note here.
- The request records have public constructors, so code that builds a connection without the parsers
  is not covered. The server host must go through them.

## Alternatives considered

- No way out. The development guide would need a Postgres with a certificate, for every contributor.
- Allow loopback hosts. The development guide uses the compose host name, which is not loopback.
- A connection-string setting for the exception. A string copied from the development guide into a
  deployment would carry it along.
- A note on ADR 0007. Accepted ADRs are immutable (the ADR index), so this is a new ADR with a
  status line on 0007 and 0015.
