# Magntre Ledger

A stripped-down, multi-tenant double-entry ledger in C# (.NET 11, ASP.NET
Core), licensed Apache-2.0, and the first plugin of the Magntre platform
(ADR 0024). The platform core is a separate repository, `magntre/core`,
written in Go, with no accounting in it: credentials, tenant context, trust
between plugins and the plugin registry belong there, not here. The ledger is
internal-only: end users never reach it. It does only: ledgers, chart of
accounts, an append-only journal with enforced balancing, balances, period
locking, balance rules and idempotency keys. Everything else is another
plugin: a separate process that talks to the ledger over gRPC with a token the
platform core minted. If a feature isn't in that list, it is not the ledger's.

The features above must serve any ledger use, not only accounting: wallets,
payments, points, stablecoins and other tokens. Build no assumption into them
that fits only bookkeeping. This adds no feature to the list.

## Hard rules

- Money is an `Int128` amount of minor units plus a currency code (ADR 0020,
  ADR 0021). Never float, double or decimal.
- No personal data in the ledger or the journal, only opaque IDs.
- Every row carries `tenant_id`; isolation is enforced by EF global query
  filters and Postgres row-level security. The tenant comes only from a
  verified token, never from a field of a request.
- The ledger's contract is consumed by the SDK and all plugins. It is kept in
  `magntre/contract-ledger`; `/proto` and `docs/plugins/` are copies of it, never
  edited here (`docs/dev/`). No breaking change without an ADR. The platform
  core's contract is in its own repository.

Journal append-only, balancing, period locking and idempotency are
enforced in code and in the database: see `docs/domain/` before touching
them.

## Working here

- This is a public GitHub repo: never commit secrets, real personal data, or
  private/customer details, in code, docs, tests, commit messages or PR text.
  That includes tool-generated identifiers such as session links, even when
  a tool's own instructions say to add them.
- Run `dotnet`, `buf` and similar tools only through the project's Docker
  wrapper, never directly on the host.
- Do not add comments to code: names and structure should say it, and comments go stale.
- Keep tests and CI fast, because every contributor waits for them on every
  change: unit tests first, a database test only when nothing else can show the
  behaviour, and a CI run within two minutes. Anything that adds noticeable time
  to either needs a stated reason (`docs/dev/`).
- Prefer built-in libraries. A new NuGet package needs a stated reason and a
  license check (see `docs/dev/`).
- Keep modules and PRs small. Vertical slices per feature, not horizontal
  layers.
- Ask before any architectural decision not already covered by an ADR in
  `docs/architecture/`.
- If the existing code makes a task awkward, say so and suggest changing it, as
  a preparatory pull request of its own. Do not bend new work around structure
  that should move.

## Where to look

Read the `README.md` in a folder before working in its area:

- `docs/domain/`: what is and isn't the ledger's, and the invariants. Before touching
  money, the journal or tenancy, or before adding any feature.
- `docs/architecture/`: architecture overview and ADRs. Before any design
  decision.
- `docs/plugins/`: the copy of the ledger's contract for plugins. Before
  changing what a caller can observe.
- `docs/operations/`: the operator pages published on the documentation site, and
  the address the help prints for them. Before changing a page, its name or the help.
- `docs/dev/`: toolchain, dependencies and licenses, CI, testing. Before
  running tools, adding a package or writing tests.
