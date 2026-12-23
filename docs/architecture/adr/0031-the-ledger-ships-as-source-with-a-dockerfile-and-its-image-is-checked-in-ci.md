# 0031: The ledger ships as source with a Dockerfile, and its image is checked in CI

Status: accepted (2026-12-23)

## Context

Nothing builds an image of the ledger, so each operator has to write their own. ADR 0014 and ADR 0015 left a
Dockerfile to a decision of its own. ADR 0025 has the TLS tests run against the ledger's image, written when part
of the restriction was to be configuration inside that image. ADR 0026 moved the restriction into code. The
platform core ships as source with a Dockerfile (core ADR 0007).

## Decision

- The `Dockerfile` at the root builds the server in the .NET SDK image and runs it, framework-dependent, in the
  chiseled ASP.NET Core image of Ubuntu: no shell, no package manager, not root, and OpenSSL 3.5. Both images are
  pinned by digest.
- The entry point is the server and the default command `serve`; `migrate` and `check` are given as the command.
  The image runs as user 1654, written in the `Dockerfile` so that a changed base image cannot make it root.
- No image is published. Whoever runs the ledger builds it from a commit.
- The key file rule of ADR 0029 is unchanged: the key and secret files belong to user 1654, or the container runs
  as their owner.
- The image declares no health check and no port.
- `scripts/image.sh` checks the image, and CI is to run it. It runs `migrate`, `check` and `serve` from the image, each with
  a read-only root filesystem, against a throwaway PostgreSQL over TLS with `ssl_groups` set to MLKEM1024, with a
  core that does not answer. A TLS client verifies the server's certificate with MLKEM1024 and is refused with
  X25519, and the server exits 0 when stopped.
- This replaces one sentence of ADR 0025: "Its tests must run against that image." The test assemblies stay in the
  .NET SDK image, since they need `openssl` and a test host, which the image does not have. The image is checked
  by the load's own check of the ClientHello (ADR 0026), without which no command runs, and by the script.

## Consequences

- A build needs Docker and reaches `mcr.microsoft.com` and `nuget.org`.
- A fix in a base image arrives only with a new digest, and only once the operator builds again.
- Nothing can be run inside the container but the server.
- The image has no time zone data and no culture data. The ledger's code may depend on neither.
- A platform that mounts secrets as root's files needs them copied to files that user 1654 owns.
- The base image holds system packages under their own licenses, GPL and LGPL among them. Publishing an image
  needs a later ADR that settles versions, verification and license notices.
- Only the architecture that CI runs on, amd64, is checked.

## Alternatives considered

- The SDK's container publish: building from a commit then needs the SDK run on a checkout and the result loaded,
  where a `Dockerfile` needs one `docker build`. It was not tried.
- Alpine or the full Ubuntu image: both have a shell and tools to keep patched.
- Self-contained publish: a runtime fix would need a new build of the application rather than a new base digest.
- Publishing to a registry now: see Consequences.
- Running the test assemblies in the image: they would run in an image other than the one shipped.
- A check without a database: it would not show that the image listens or that `migrate` works in it.
