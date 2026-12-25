# 0046: A reversing entry names the entry it reverses

Status: accepted (2026-12-25)

## Context

The journal is append-only, so a wrong entry is corrected by posting new ones (ADR 0006, 0011, 0017). Nothing
links the correction to what it corrects. A reader of the books cannot tell which entry was reversed, and two
callers can each reverse one entry under their own external IDs, booking the correction twice. ADR 0006 and
0017 leave this open.

## Decision

- `AppendEntry` takes an optional `reverses_entry_id`. The entry is otherwise any append, with the caller's own
  external ID and lines. The ledger never posts an entry by itself, so it makes up no external ID.
- The link means a full reversal: the lines are those of the reversed entry with debit and credit swapped, each
  as many times as before and in any order. A copy with the sides unchanged is not one.
- The reversed entry is one of the same tenant and ledger.
- An entry is reversed at most once.
- The posting date is in an open period and is not before the reversed entry's. An entry of a locked period is
  reversed this way too: with a lock through 31 December, an entry dated 15 December is reversed by one dated
  in January.
- The reference is part of what tells a repeat from a conflict, an absent one comparing as absent (ADR 0006).
  A resend under the same external ID is a repeat, also after the entry was reversed again.
- Every other append rule applies unchanged, balance rules included.
- The ledger refuses a new entry, with these values of `magntre-refusal`, in this order and before the period
  lock and the balance rules. A repeat, or other content under a used external ID, is answered first, as for any
  append, and so is an entry that breaks a rule of its own, such as balancing.
  - `NO_SUCH_ENTRY`, `NOT_FOUND`: the ledger does not have the entry to reverse, the same for another tenant's
    or ledger's;
  - `ALREADY_REVERSED`, `FAILED_PRECONDITION`: with the ID of the entry that reversed it in the trailer
    `magntre-reversed-by-entry-id`. It is not `ALREADY_EXISTS`, which means that the external ID has other
    content. A caller so refused does not send the reversal again: it reads the entry that reversed, which
    takes `ledger.read`. Of two reversals sent at once, the second is answered this way too;
  - `LINES_DO_NOT_MIRROR`, `INVALID_ARGUMENT`;
  - `DATE_BEFORE_REVERSED_ENTRY`, `INVALID_ARGUMENT`.
- The database enforces the same rules, whoever writes. Code checks them before the insert, so a refused
  reversal never holds the reference and nothing fails at commit for a bad request.
- `GetEntry` answers `reverses_entry_id` and `reversed_by_entry_id`.

## Consequences

- A reversal can itself be reversed, which restores the effect of the first entry. That entry stays linked to
  its first reversal and cannot be linked a second time. To undo its effect again, the latest entry of the chain
  is reversed. A reader follows `reversed_by_entry_id` to the end: after an odd number of reversals the effect
  is undone.
- A partial correction or a refund is an ordinary entry without a link, and so is a correction that a balance
  rule refuses, such as of a credit already spent (ADR 0023). The ledger does not know it as a reversal.
- At most once binds the entries that carry the link. The mirrored lines without it are an ordinary append,
  so a caller that corrects in full sends the link.
- A caller allowed to append can reverse an entry another caller posted, which also uses up that entry's one
  link. It could already post the mirrored lines without the link (ADR 0037).
- It is built before 0.1, so the new refusal reasons are not a break (ADR 0006).

## Alternatives considered

- A convention in the external ID: nothing enforces it, and it takes the caller's keys.
- A link without the mirror rule: the word "reverses" would then prove nothing to a reader.
- A method that builds the mirrored lines itself: it can be added later and the link does not need it.
- Partial reversals with amounts: they need a rule for what is left to reverse.
- A table of links: the same data with one more table to isolate and grant.
