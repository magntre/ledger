# Magntre Ledger

[![CI](https://github.com/magntre/ledger/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/magntre/ledger/actions/workflows/ci.yml)
[![CodeQL](https://github.com/magntre/ledger/actions/workflows/github-code-scanning/codeql/badge.svg)](https://github.com/magntre/ledger/actions/workflows/github-code-scanning/codeql)
[![License](https://img.shields.io/github/license/magntre/ledger)](LICENSE)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4)](global.json)
[![PostgreSQL 19](https://img.shields.io/badge/PostgreSQL-19-4169E1)](docs/operations/README.md)

The official ledger plugin of the Magntre ecosystem: a small, multi-tenant,
double-entry ledger written in C# on PostgreSQL. It is for anything that has to
count value exactly: books of account, wallets, payments, points, stablecoins and
other tokens.

> [!IMPORTANT]
> **Early development, not ready for use.** There is no [release](docs/releases.md). The ledger
> rules and their storage are built and tested, and the server listens, checks
> tokens and registers with the platform core. Its gRPC API has nine methods yet:
> creating a ledger, creating an account, appending an entry, reading an entry, reading a balance, reading a trial balance, listing accounts, listing
> the lines of an account and locking a period.

## Features

- **Balanced, append-only journal.** Every entry balances in each currency, and
  database triggers reject updates, deletes and truncates of the journal.
- **Exact amounts.** A 128-bit integer number of minor units plus an asset code.
  No floating point.
- **Idempotent writes.** A request repeated with the same key and content is
  answered with what was stored the first time, so a caller that lost the answer
  can safely send it again. The same key with other content is a conflict.
- **Balances by date**, computed from the journal.
- **Period locking.** A forward-only date on or before which nothing more can be
  posted.
- **Balance rules.** An account can refuse to go below zero.
- **Tenant isolation in two layers:** query filters in the application and
  row-level security in the database.
- **No personal data.** The ledger holds opaque identifiers only.

The exact rules are in [docs/domain/](docs/domain/README.md).

## Where it fits

The ledger is the first plugin of the Magntre platform. The
[platform core](https://github.com/magntre/core), a separate repository, handles
identity, policy, the plugin registry and tokens. Plugins call each other
directly, and the ledger is internal: end users never reach it.

This is the design being built. Only part of it runs today:

```mermaid
flowchart LR
    plugin[Another plugin] -- gets a token --> core[Platform core]
    plugin -- gRPC call with the token --> ledger[Ledger]
    ledger -- reads signing keys --> core
    ledger --> db[(PostgreSQL)]
```

## Getting started

You need Git and Docker Engine 25 or later with the Compose plugin. Nothing else is installed on
your machine: every tool runs in a container through `./dev`.

```sh
git clone https://github.com/magntre/ledger.git
cd ledger
./dev dotnet restore --locked-mode
./dev dotnet build --no-restore
./dev dotnet-db test --solution Magntre.Ledger.slnx --no-restore
```

The last command starts a throwaway PostgreSQL for the tests and leaves it
running. Stop it with `docker compose -f compose.yaml down`.

The server executable documents its own commands:

```sh
./dev dotnet run --project src/Magntre.Ledger.Server -- --help
```

## Container image

No image is published. Build one from a commit, and tag it with that commit:

```sh
docker build -t magntre-ledger:<commit> https://github.com/magntre/ledger.git#<commit>
docker run --rm magntre-ledger:<commit> serve --help
```

The image starts `serve` unless it is given another command, `migrate`, `check` or `status`. The help of each lists its
variables. The database has to be set up and migrated before `serve` starts, as `migrate --help` says.
`migrate` takes variables of its own, and `serve` refuses to start while one of them is set, so keep them out of
`ledger.env`.

The image runs as user 1654, which has to own the server's key and secret files, with no permission for their group
or others; or run the container with `--user` set to their owner. The example mounts `pki/`, which holds the files
`serve` needs and nothing else, at `/pki`. The variables in `ledger.env` name them by their paths in the container,
such as `/pki/server.pem`, and set `MAGNTRE_LISTEN=0.0.0.0:8443`. The server role's password file goes there too,
named by `PGPASSFILE`. [Running serve with the platform core](docs/operations/serve-setup.md) goes through the
whole setup, Kubernetes included.

```sh
docker run --read-only --env-file ledger.env -v "$PWD/pki:/pki:ro" -p 127.0.0.1:8443:8443 magntre-ledger:<commit>
```

## Documentation

| Topic | Where |
| --- | --- |
| Running and operating the ledger | [Documentation site](https://magntre.github.io/ledger/operations/) |
| Ledger rules and invariants | [docs/domain/](docs/domain/README.md) |
| The contract for plugins | [docs/plugins/](docs/plugins/README.md) |
| Architecture decisions | [docs/architecture/adr/](docs/architecture/adr/README.md) |
| Development, testing and CI | [docs/dev/](docs/dev/README.md) |
| Dependencies and their licenses | [docs/dev/licenses.md](docs/dev/licenses.md) |

## Repository layout

| Path | Contents |
| --- | --- |
| `proto` | The ledger's gRPC contract, copied from [`magntre/contract-ledger`](https://github.com/magntre/contract-ledger) |
| `src/Magntre.Ledger` | The domain: money, entries and their rules, with no dependencies |
| `src/Magntre.Ledger.Persistence` | PostgreSQL storage, migrations and tenant isolation |
| `src/Magntre.Ledger.Server` | The executable: `serve`, `migrate`, `check` and `status` |
| `src/Magntre.Sdk.Tokens` | Verifies platform core tokens, keeps the core's key set fresh and holds the platform's TLS rules. No dependencies and nothing of the ledger's |
| `src/Magntre.Sdk.Grpc` | Fetches the platform core's key set over gRPC |
| `src/Magntre.Sdk.AspNetCore` | Refuses a call without a valid platform core token, for an ASP.NET Core host |
| `tests/` | Tests for each of the above |

## Versions

How the contract in `proto/` and `docs/plugins/` may change is under
[Versions](https://github.com/magntre/contract-ledger#versions) in its repository.

## Contributing

Bug reports and questions are welcome as
[issues](https://github.com/magntre/ledger/issues).
[CONTRIBUTING.md](CONTRIBUTING.md) says how to propose and make a change.

## Security

Please do not report a vulnerability in a public issue. [SECURITY.md](SECURITY.md)
says how to report one privately.

## License

[Apache License 2.0](LICENSE).
