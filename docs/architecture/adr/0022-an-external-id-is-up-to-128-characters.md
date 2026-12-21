# 0022: An external ID is up to 128 characters

Status: accepted (2026-12-22)

## Context

An external ID is the caller's key: the idempotency key of an entry (ADR 0005, ADR 0010), and the
key an account (ADR 0012) or a ledger (ADR 0013) is created with. It has been 1 to 64 characters
from ASCII letters, digits and `- _ . : /`.

The core is meant to back any ledger, tokens included (ADR 0020). A caller that books a transfer on
a public network keys the entry naturally by the transaction's identifier. A hexadecimal
transaction hash with its `0x` prefix is 66 characters, and a base58 transaction signature is about
88. The domain docs ask a plugin to prefix its keys until credentials decide key spaces, and a
transfer within a transaction may need an index after the hash, so a key such as
`pay:0x<64 hex digits>:3` is 72 characters, and a prefixed base58 signature about 100. None
fit in 64. A caller would have to hash or shorten its key and keep a mapping, and the key would no
longer be the identifier anyone can look up.

## Decision

- An external ID is 1 to 128 characters. The allowed characters do not change: ASCII letters,
  digits and `- _ . : /`. Hexadecimal, base58 and base64url keys fit. Standard base64 does not,
  because `+` and `=` stay refused, so a caller converts it to base64url.
- The same format stays shared by entry, account and ledger keys, so all three widen together.
- The checks on `entries`, `accounts` and `ledgers` become
  `char_length(external_id) <= 128 AND external_id ~ '^[A-Za-z0-9_.:/-]+$'`, in the shape of the
  currency check (ADR 0020). The number in the model's check comes from `ExternalId.MaxLength`.
  The columns are already `text` with the `"C"` collation, so no column is retyped.
- A database test runs one list of keys through the three stored checks and compares the result
  with what `ExternalId` accepts, so the length and the character set cannot drift apart unseen.
  It replaces three tests that inserted each key into each table.

## Consequences

- A key built from public data, such as a transaction hash, can be computed by anyone, so a plugin
  should still prefix it. Plugins that share a ledger share its key space (ADR 0005), and until
  credentials decide key spaces another plugin on the same ledger could take such a key first.
- Keys are compared byte for byte (ADR 0005), and a hexadecimal hash has no fixed letter case: the
  same hash in upper and lower case is two keys, and an entry sent under both is booked twice. A
  plugin that keys by a hash always sends it in one case.
- A longer key is more room for personal data. The rule does not change: a plugin should use
  opaque keys (docs/domain).
- After the 0.1 release the limit can grow in a minor release, but cannot shrink without a major
  version, because a caller may already hold longer keys (ADR 0006).
- The migration replaces three checks. Each new check is validated against every row of its table
  under an exclusive lock; no row can fail it, because every stored key met the stricter old one.
  The core has no deployment, so this is cheap now. There is no downgrade (ADR 0007).
- ADR 0004 and ADR 0005 are partly superseded: an external ID is no longer at most 64 characters.

## Alternatives considered

- Keep 64 and let callers hash long keys: the key stops being the identifier anyone can look up,
  and every caller keeps a mapping.
- 100 characters: fits the examples above with little room for a prefix and an index.
- 255 characters: more room than any example needs, and more room for data in keys.
- Allow `+` and `=` for standard base64: widens the character set for one encoding when base64url
  already fits.
