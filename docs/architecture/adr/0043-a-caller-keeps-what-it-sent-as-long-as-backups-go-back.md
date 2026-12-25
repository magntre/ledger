# 0043: A caller keeps what it sent for as long as the backups go back

Status: accepted (2026-12-25)

## Context

A restore loses what the ledger accepted after the backup (ADR 0007). Only the callers can send it again, and
the keys make that safe (ADR 0010, 0012, 0013). The contract asked a caller to keep a key and its content only
until the call was answered, so a caller that followed it could not repair a restore.

## Decision

- A caller keeps the key and the content of every create and append, answered or not, for as long as a backup
  of the ledger that could be restored goes back. Content is what it needs to send the same call again: for a
  ledger its key, for an account its ledger, key and balance rule, for an entry its ledger, key, posting date
  and lines in their order. It keeps the order of its appends too, to send them again in it.
- A ledger or account made again after a restore has a new ID. The caller that made it keeps the old one and
  gives both to every other caller that uses it, before that caller sends its entries or its lock again.
- A caller that locks periods keeps the latest date it locked each ledger through, or sent to lock and got no
  answer for.
- How far the backups go back is the operator's to say, and the operator tells whoever runs each caller.
- The ledger does not enforce this and stores nothing for it.

This replaces the last point of the decision of ADR 0013, that a plugin keeps a key until it has the answer.

## Consequences

- A restore can be repaired by sending again, if the callers kept to this.
- A caller stores what it sent for as long as the operator keeps backups. An operator who keeps backups for
  longer asks more of every caller.
- What a caller did not keep is lost, as before. The operator page on backup and restore says what to do.

## Alternatives considered

- Keep "until answered" and only warn operators: a restore then loses whatever was answered after the backup,
  with no way to bring it back.
- The ledger hands out what it accepted, for callers to replay: after a restore it no longer has the part that
  was lost.
- A fixed period in the contract: it would be wrong for every operator who keeps backups for longer.
