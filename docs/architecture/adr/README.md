# Architecture Decision Records

One ADR per architectural decision, so decisions are not relitigated. An
ADR is immutable once accepted: to change a decision, write a new ADR that
supersedes it and update the old one's status line.

ADR 0003 to ADR 0023 were written when this repository was called the core. They
say "the core" for what is now the ledger, and name projects and types as they
were then (`Magntre.Core.Persistence`, `CoreDbContext`). They are not edited.

## Format

File name: `NNNN-short-title.md`, numbered in order.

```
# NNNN: Title

Status: proposed | accepted (date) | accepted (date), partly superseded by NNNN (what), repeated for each | superseded by NNNN

## Context
## Decision
## Consequences
## Alternatives considered
```

## Index

- [0001](0001-target-dotnet-11.md): Target .NET 11
- [0002](0002-xunit-v3-testing-platform.md): xUnit v3 in Microsoft.Testing.Platform mode
- [0003](0003-amounts-are-never-negative.md): Amounts are never negative; direction is a debit or credit side
- [0004](0004-journal-entries-balance-per-currency.md): A journal entry balances in each currency and is rejected with a reason
- [0005](0005-postgres-persistence-with-two-layers-of-tenant-isolation.md): Postgres persistence, tenant isolation in two layers, entry identity
- [0006](0006-additive-within-a-major-for-the-schema-and-proto.md): Within a major version, the schema and `/proto` only grow
- [0007](0007-migrations-run-as-a-one-off-command-with-a-strict-schema-lock.md): Migrations run as a one-off command, and the server refuses a schema that does not match
- [0008](0008-the-database-raises-when-the-tenant-setting-is-missing.md): The database raises when the tenant setting is missing
- [0009](0009-journal-tables-and-the-rules-the-database-enforces-on-them.md): Journal tables, the posting date, and the rules the database enforces on an entry
- [0010](0010-a-repeated-append-is-answered-from-the-stored-entry.md): A repeated append is answered from the stored entry, and an append waits a bounded time
- [0011](0011-the-database-rejects-every-update-delete-and-truncate-of-the-journal.md): The database rejects every update, delete and truncate of the journal
- [0012](0012-an-account-is-created-with-a-key-and-a-repeat-returns-the-stored-account.md): An account is created with a key, and a repeat returns the stored account
- [0013](0013-a-ledger-is-created-with-a-key-and-a-repeat-returns-the-stored-ledger.md): A ledger is created with a key, and a repeat returns the stored ledger
- [0014](0014-the-operator-documentation-is-the-executables-help.md): The operator documentation is the executable's help
- [0015](0015-setup-recipes-live-on-a-documentation-site-built-from-the-repositories-own-markdown.md): Setup recipes live on a documentation site built from the repositories' own markdown
- [0016](0016-the-core-refuses-a-database-connection-that-does-not-check-the-server.md): The core refuses a database connection that does not check the server
- [0017](0017-a-period-is-locked-by-a-forward-only-date-that-the-database-enforces-against-every-append.md): A period is locked by a forward-only date that the database enforces against every append
- [0018](0018-a-line-carries-the-posting-date-of-its-entry-stamped-by-the-database.md): A line carries the posting date of its entry, stamped by the database
- [0019](0019-a-balance-is-read-from-the-lines-of-one-account-in-one-statement.md): A balance is read from the lines of one account in one statement
- [0020](0020-a-currency-code-may-name-any-asset.md): A currency code may name any asset
- [0021](0021-an-amount-is-a-128-bit-number-of-minor-units.md): An amount is a 128-bit number of minor units
- [0022](0022-an-external-id-is-up-to-128-characters.md): An external ID is up to 128 characters
- [0023](0023-an-account-can-refuse-a-balance-below-zero.md): An account can refuse a balance below zero
- [0024](0024-the-platform-core-is-a-separate-repository-and-the-ledger-is-its-first-plugin.md): The platform core is a separate repository, and the ledger is its first plugin
- [0025](0025-the-ledger-follows-the-platform-cores-cnsa-2-0-token-and-connection-rules.md): The ledger follows the platform core's CNSA 2.0 token and connection rules
- [0026](0026-the-tls-group-is-restricted-for-the-whole-process-by-openssl-configuration.md): The TLS group is restricted for the whole process by OpenSSL configuration
- [0027](0027-the-sdk-calls-the-platform-core-with-grpc-dotnet-from-a-project-of-its-own.md): The SDK calls the platform core with grpc-dotnet, from a project of its own
- [0028](0028-an-incoming-call-is-checked-by-middleware-and-refusal-log-lines-are-limited.md): An incoming call is checked by middleware, and refusal log lines are limited
- [0029](0029-serve-opens-one-tls-listener-after-the-start-up-check-with-fixed-limits.md): `serve` opens one TLS listener after the start-up check, with fixed limits
- [0030](0030-the-ledger-registers-its-scopes-with-the-platform-core.md): The ledger registers its scopes with the platform core
- [0031](0031-the-ledger-ships-as-source-with-a-dockerfile-and-its-image-is-checked-in-ci.md): The ledger ships as source with a Dockerfile, and its image is checked in CI
- [0032](0032-the-ledgers-contract-stands-apart-from-its-code-and-its-scopes-carry-its-name.md): The ledger's contract stands apart from its code, and its scopes carry its name
- [0033](0033-a-ledger-is-created-over-grpc.md): A ledger is created over gRPC
- [0034](0034-the-limits-on-calls-and-database-connections-will-be-settings.md): The limits on calls and database connections will be settings
- [0035](0035-an-account-is-created-over-grpc.md): An account is created over gRPC
- [0036](0036-each-row-records-the-caller-that-created-it.md): Each row records the caller that created it
- [0037](0037-an-entry-is-appended-over-grpc.md): An entry is appended over gRPC
- [0038](0038-a-balance-is-read-over-grpc.md): A balance is read over gRPC
- [0039](0039-a-trial-balance-is-read-in-one-capped-statement.md): A trial balance is read in one capped statement
- [0040](0040-the-lines-of-an-account-are-listed-in-pages.md): The lines of an account are listed in pages
- [0041](0041-one-entry-is-read-whole.md): One entry is read whole
- [0042](0042-a-period-is-locked-over-grpc.md): A period is locked over gRPC
- [0043](0043-a-caller-keeps-what-it-sent-as-long-as-backups-go-back.md): A caller keeps what it sent for as long as the backups go back
- [0044](0044-no-running-balance-is-stored.md): No running balance is stored
- [0045](0045-status-asks-the-running-server-for-its-certificate.md): `status` asks the running server for its certificate
- [0046](0046-a-reversing-entry-names-the-entry-it-reverses.md): A reversing entry names the entry it reverses
- [0047](0047-how-a-release-is-made-and-checked.md): How a release is made, and what checks its compatibility
- [0048](0048-the-contract-is-kept-in-its-own-repository.md): The ledger's contract is kept in its own repository
- [0049](0049-the-contract-changes-taken-before-0-1.md): The contract changes taken before 0.1
