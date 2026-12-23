# 0026: The TLS group is restricted for the whole process by OpenSSL configuration

Status: accepted (2026-12-23), partly superseded by 0031 (the tests stay in the .NET SDK image once there is an image too, which has a check of its own)

## Context

ADR 0025 has the ledger's connections to the platform core and its plugin listener use the algorithms of
the core's specification and no others, without relying on the defaults of the TLS library. .NET 11 can set
the protocol version, the cipher suite and the checking of certificates for one connection, but has no
setting for the key exchange group. By default it does not offer MLKEM1024, and it accepts classical and
hybrid groups.

## Decision

- The group comes from OpenSSL's configuration. The SDK holds `Groups = MLKEM1024` and
  `PlatformTls.Load()` hands it to OpenSSL from memory, through OpenSSL's own functions. There is no file
  to ship and no environment variable to set.
- A program calls `PlatformTls.Load()` before anything uses TLS. The ledger's server calls it from a module
  initializer, so that nothing in the server runs before it, and a test reads what its database connections
  offer. Both arrive with the server's first use of the SDK.
- The load fails unless OpenSSL takes the setting and a ClientHello that the process then writes, into
  memory, offers MLKEM1024 and no other group. The SDK makes no TLS profile before a successful load.
- The protocol (TLS 1.3), the cipher suite, the ban on resumption and the checking of the peer's certificate
  chain are set in code, for each connection.

## Consequences

- The setting covers every TLS connection of the process, not only those to the platform core and other
  plugins. Each TLS server the ledger connects to must accept MLKEM1024, and so must every TLS client added
  to the process later.
- That includes the database. The PostgreSQL server must list MLKEM1024 in `ssl_groups`, a setting of
  PostgreSQL 18 and later whose default does not include it, and must run on OpenSSL 3.5 or later. A database
  service that does not allow this cannot be used. This widens ADR 0025, which left the database connection
  out: its group now follows the same rule.
- A load that is missing or too late cannot be detected inside the process, because .NET keeps what it set up
  before the load. The other end detects it: without the load .NET does not offer MLKEM1024, so a peer that
  accepts only that group refuses the connection. The platform core is such a peer. PostgreSQL is one when
  `ssl_groups` holds MLKEM1024 alone. That is recommended rather than required, because every other client of
  that database server, `psql` and backup tools included, then needs the group too.
- The restriction is in code, not in configuration of the image as ADR 0025 expected. It replaces the TLS
  defaults of the system's OpenSSL configuration.
- The SDK calls native functions of OpenSSL, in the library of the version that .NET loaded. It needs Linux
  and OpenSSL 3.5 or later. OpenSSL 4 is not tested.
- Until the ledger has an image, the tests that restrict the group run in the .NET SDK image. ADR 0025 has
  them run against the ledger's image once there is one.

## Alternatives considered

- Set the group for each connection: .NET has no way to.
- A configuration file named by `OPENSSL_CONF`: it holds whatever the order of calls, but every image and
  installation has to ship the file and set the variable, and the file replaces the whole system
  configuration.
- Set `OPENSSL_CONF` from inside the process: it has no effect once anything has loaded OpenSSL.
- Start the process again with `OPENSSL_CONF` naming a file held in memory: no late load, but a process that
  replaces itself is harder to run, debug and test.
- Keep classical or hybrid groups in the configuration for the database: the ledger would offer and accept,
  on every connection, groups that the core's specification forbids.
- No check after the load: a setting that OpenSSL ignored would leave the listener accepting classical groups
  without any sign of it.
