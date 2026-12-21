# 0020: A currency code may name any asset

Status: accepted (2026-12-22)

## Context

The core is meant to back any ledger, not only a company's books: wallets, payments, loyalty
points, stablecoins and other tokens. A ledger of those holds amounts in assets that have no
three-letter code. Token tickers are often four or five letters, and the same token issued on two
networks is two different claims that a ledger has to keep apart.

A currency code has been exactly three uppercase ASCII letters, in the `CurrencyCode` type and in
the database (`character(3)` and a check, ADR 0009), and ADR 0005 states the same rule.

The code is stored on every line and is carried in the index that balances read (ADR 0019), so
its length is paid for by every line. It must not be a place where a plugin can put personal data
(`AGENTS.md`). A change to the type of a stored journal column is free before the 0.1 release and
needs a major version after it (ADR 0006).

## Decision

- A currency code is 1 to 16 characters: uppercase ASCII letters `A` to `Z` and digits, starting
  with a letter, with a single `.`, `-` or `_` allowed between two of them. `USD`, `A`, `TOKN`,
  `TOKN.NET1` and `TOKN-NET2` are codes; `usd`, `1USD`, `USD.`, `USD..X`, a space and any
  non-ASCII letter are not. Parsing stays strict: nothing is trimmed and the case is not changed.
- The type keeps its name, `CurrencyCode`, and the word "currency" stays in the docs, reasons and
  logs. An asset that a ledger counts in is its currency, and the name is already read by callers
  and by anyone who searches the logs.
- The core treats the code as opaque. It never reads a network, an issuer or a contract out of it.
  Whether a token on two networks is one asset or two is the caller's choice, made by sending one
  code or two. Two codes are recommended, because once two assets share a code nothing in the
  journal can tell them apart.
- `lines.currency` is `text` with a check of the same length and shape. It is not `character(n)`:
  Postgres pads that type with spaces to its length, and `CurrencyCode` refuses a padded value
  read back.
- The length in the model's check comes from `CurrencyCode.MaxLength`, and a database test runs a
  list of codes through the stored check and compares the result with what `CurrencyCode`
  accepts, so the two rules cannot drift apart unseen.

## Consequences

- An asset code of up to 16 characters fits on every line and in the balance index. A code that
  names a network and a contract in full (around 100 characters) does not; a plugin that needs one
  keeps it and maps it to a short code.
- Lowercase letters, `@`, `/` and spaces are refused, which keeps an e-mail address or a wallet
  address out of the code. A code can still carry personal data if a plugin builds one from it, so
  a plugin should not.
- The core still does not know how many decimal places an asset has (docs/domain). Two callers
  that post the same code with a different number of decimals both balance, and the balance of
  that code is wrong. A per-ledger list of accepted codes, each with its decimals, is left to the
  ledger rule that decides which codes a ledger accepts, which is not decided.
- The migration rewrites `lines` and its balance index. The core has no deployment, so this is
  cheap now.
- ADR 0005 and ADR 0009 are partly superseded: a currency code is no longer three letters, and the
  column is no longer `character(3)`.

## Alternatives considered

- Keep three letters and let a plugin invent a three-letter code for each token: the codes run
  out, and they read as currencies that they are not.
- A structured identifier of network, standard and contract address: around 100 characters on
  every line and in the index, with lowercase hexadecimal that the code then has to allow, and the
  core would parse something it never uses.
- Rename `CurrencyCode` to an asset code: touches every file, reason and log field, and changes no
  behaviour.
- `character varying(16)`: the same as `text` with a length check, with the length in two places.
