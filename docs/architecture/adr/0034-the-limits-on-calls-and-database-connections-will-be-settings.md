# 0034: The limits on calls and database connections will be settings

Status: accepted (2026-12-24)

## Context

ADR 0033 fixes how many calls `serve` runs at once, 40 in all, 20 of one caller and 10 of one tenant, and keeps at
most 50 database connections. The numbers that suit a deployment depend on its hardware, its PostgreSQL and how
many plugins and servers it runs. As constants, they take a new build to change.

## Decision

- An operator will be able to set the three limits on calls and the number of database connections. The numbers of
  ADR 0033 are the defaults.
- `serve` will refuse to start with limits that do not fit together, such as more calls than database connections.
- The limit of 64 KiB on a request message stays fixed, because callers rely on it.
- This is not built yet. Whether the limits of ADR 0029 on connections and streams become settings too is decided
  when it is.

## Consequences

- Until it is built, the numbers are fixed, and an operator can only add servers. Each server has its own limits and
  uses up to 40 database connections, so three, an upgrade's extra one included, can pass PostgreSQL's default of
  100: raise its `max_connections` first.
- A plugin cannot count on the numbers of ADR 0033 at every deployment once they are settings. The contract page
  then has to call them defaults.

## Alternatives considered

- Keeping the numbers fixed: less to document and test, and no way to tune a busy deployment without a new build.
- Building it now: no method that appends is served yet, so there is no real load to check the settings against.
