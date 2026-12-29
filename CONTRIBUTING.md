# Contributing

Thank you for your interest in the Magntre ledger. It is in
[early development](README.md), so much is still moving. Everyone taking part
follows the [code of conduct](CODE_OF_CONDUCT.md).

## Before you start

- Bug reports and questions are welcome as
  [issues](https://github.com/magntre/ledger/issues).
- Open an issue before starting a large change.
- Report a vulnerability privately, as [SECURITY.md](SECURITY.md) describes.
- Check that the change belongs here. The ledger does ledgers, a chart of
  accounts, an append-only journal that always balances, balances, period
  locking, balance rules and idempotency keys. Anything else is another plugin.
  Identity, tokens and the plugin registry belong to the
  [platform core](https://github.com/magntre/core).

## Development

You need Git and Docker Engine 25 or later with the Compose plugin. Every tool runs in a container
through `./dev`; [docs/dev/](docs/dev/README.md) covers the commands, tests,
migrations and build policy.

## Rules for code

- Money is an `Int128` number of minor units plus an asset code. Never `float`,
  `double` or `decimal`.
- The ledger holds no personal data, only opaque identifiers.
- Every row belongs to a tenant, and the tenant never comes from a field of a
  request.
- No comments in code: names and structure should say it.
- Write a unit test where one can show the behaviour, and a database test only
  where nothing else can. The whole CI run is meant to finish within two minutes.
- Prefer built-in libraries. A new package needs a stated reason and a
  [license check](docs/dev/licenses.md).
- No breaking change to the ledger's `/proto` contract without an ADR. Changes to
  stored data and the contract follow
  [ADR 0006](docs/architecture/adr/0006-additive-within-a-major-for-the-schema-and-proto.md).

## Pull requests

- Keep them small, about 500 lines without tests, one change at a time.
- Agree a new architectural decision first, and record it as an
  [ADR](docs/architecture/adr/README.md).
- If existing code makes your change awkward, change that first, in a pull
  request of its own.
- Never include secrets, real personal data or private details, in code, tests,
  commit messages or the pull request text.
- CI must pass.

Contributions are licensed under the [Apache License 2.0](LICENSE), as section 5
of the license describes.
