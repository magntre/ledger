# 0024: The platform core is a separate repository, and the ledger is its first plugin

Status: accepted (2026-12-22), partly superseded by 0025 (the certificate thumbprint), partly superseded by 0028 (refusal log lines are limited), partly superseded by 0030 (the ledger registers itself and holds a secret)

## Context

This repository has been "the core": a ledger with its own tenants, journal, balances and period locks,
plus, on paper, credentials, a plugin registry and the gRPC contract that plugins use. Nothing of the
second half exists. The first half is complete, and nothing outside its tests calls it yet (ADR 0005
to ADR 0023).

The second half is not about accounting. Verifying who a caller is, deciding which plugin may act for
which tenant, and letting plugins find and trust each other is the same work for a ledger, a wallet
service or any other plugin, and it has to exist before the ledger can be called at all. Building it in
this repository would leave two roles in one codebase: a platform that any modular system could use, and
a ledger whose guarantees are enforced in its database. ADR 0005 closed that door: "the core is never
split into services".

The ledger is meant to back any ledger use (ADR 0020, ADR 0021). That stays true. What changes is who
owns the pieces that are not a ledger.

## Decision

- **Two repositories and two processes.** The platform core is a new repository, `magntre/core`, written
  in Go. It has no money, ledger, journal or accounting word in its code, protos or documents. This
  repository is the ledger: a separate process, the first plugin of the platform. It keeps ADR 0003 to
  ADR 0023 and `docs/domain/`, and is renamed `magntre/ledger` in a pull request of its own. Because it is
  written in another language than the ledger, a written specification and a conformance kit are the
  contract between them, not shared code. The reasons for Go are the platform core's own ADR 0001.
- **The platform core is the authority on identity and policy, and is not in the call path.** A caller, a
  plugin or a machine client, authenticates to the platform core and asks for a token for one target
  service and one tenant. The platform core decides at that moment: whether the caller is enabled for the
  tenant, and whether it may call that service and those methods. The caller then calls the target
  directly. A forwarding proxy, if one is wanted, is a plugin and not part of the platform core: the
  platform core tells it how to route with the same registry listing that other plugins read. It would
  need tokens issued on behalf of the original caller, which the platform core's specification adds when
  a proxy is built.
- **What the ledger relies on is the token.** It is signed by the platform core and carries one audience,
  which names the target service, the tenant, the calling plugin or client, an expiry, an identifier, the
  allowed methods as full gRPC paths, the time it was issued, and, when the caller authenticated with a
  certificate, that certificate's thumbprint (RFC 8705). A token without a thumbprint is for a caller that
  has no certificate, such as a machine client, and has the shorter life. The platform core issues one
  only to a caller that its configuration lists without a certificate. The ledger verifies the signature
  against the key set that the platform core publishes, with one asymmetric algorithm fixed by the
  specification and no other accepted, and checks the expiry with a small allowance for clock difference,
  that the time from issue to expiry is within the limit the specification sets, which is a few minutes at
  most, the audience, the method, and, for a token with a thumbprint, that the connection presents that
  certificate. It takes the tenant only from the token, never from a field of a request (ADR 0005 stays),
  and no message of the ledger's `/proto` has a tenant field. It never accepts a call that it cannot
  verify, and while it has no key set it reports that it is not ready. Its listener accepts only TLS
  connections, because a token without a thumbprint is a bearer token. It never logs, traces or returns a
  token, and it logs and counts each refusal with its reason. The caller and the token's identifier go in
  that log only from a token whose signature verified. Where the key set is published, and the
  certificates used to fetch it, come from the ledger's own configuration, never from a request, and it is
  fetched only over a connection that verifies the platform core's certificate.
- **The details of the token live in the platform core's repository.** The claim names, the algorithm, how
  the token is attached to a call and what the connection must present, the lifetimes (a few minutes at
  most), the allowance for clock difference, where the key set is published and how often it is read, key
  rotation, the errors, the registry listing and the conformance kit are specified there, with ADRs of
  its own. A change of them is not an ADR here, as long as the ledger can still rely on what the previous
  bullet says. The bound of a few minutes on a token's life is part of that: raising it needs a new ADR
  here, because it sets how long a withdrawn caller keeps working.
- **The period lock is granted to a caller by name, and never to a caller that also appends.** That is a
  rule of the platform core's policy, which grants methods per caller and refuses by default. It is
  granted only to a caller that has a certificate, so that its token is bound, because a lock cannot be
  taken back. The ledger holds to it as far as it can see: it refuses a lock whose token also lists an
  append, or has no thumbprint.
- **The registry and the credentials are the operator's configuration of the platform core.** A plugin
  cannot register itself, so it cannot claim another plugin's name. The operator provisions plugin
  certificates. The platform core has no database for now.
- **The ledger enforces its own limits.** With no platform core in the call path, it caps concurrent
  appends per caller and per tenant itself. This is what ADR 0010 meant by the host. Its numbers and its
  answer are decided with the first gRPC service.
- **A .NET SDK grows out of the ledger.** The ledger writes its own token client, discovery and token
  verifier in a project of their own, behind small interfaces, and they pass the platform core's
  conformance kit. Once they are usable and their shape is stable, they are extracted into a separate
  repository, `magntre/sdk-dotnet`, and the ledger then uses the package. They are not published before
  that. The platform core keeps its own Go client and verifier packages for Go plugins.
- **ADR numbers are per repository.** The platform core's start at 0001. A reference across repositories
  names the repository, for example `core ADR 0001`.
- **The order of work**: this ADR; the rename; the platform core's repository with its ADR 0001; the
  platform core's token path; then, here, token verification and the first gRPC service, creating a ledger.

## Consequences

- ADR 0005 is partly superseded: the core is no longer one application that is never split. The tenant
  still comes from the caller's verified identity and never from a request field, and "verified
  credential" now means a token that the platform core minted. How credentials are looked up before the
  tenant is known, and which tenants a credential may act on, are decided by the platform core. What
  ADR 0005 leaves open about them is no longer open here.
- ADR 0010 names "the host" for the limit on concurrent appends. After this ADR the host is the ledger.
- ADR 0006 applies to each repository's own proto, and to the token specification, separately.
- `docs/domain/` says the core in many places, and means the ledger. The rename pull request makes the
  words match, and `AGENTS.md` changes in this one.
- ADR 0014 and ADR 0015 (operator documentation and the documentation site) get a second source, and
  the address that the help prints changes with the rename. Nothing is released, so the promise of
  ADR 0015 about the address a released executable prints does not bind yet.
- A platform core that is down stops new tokens, and calls that already hold a live token carry on until
  it expires. An outage longer than a token's life stops every call, and a ledger that starts while the
  platform core is down has no key set and serves nothing until it can fetch one. This is accepted until
  0.1.
- A caller that is disabled, or whose certificate is compromised, keeps working until its live tokens
  expire. There is no revocation list, so the token's life is the longest cut-off time. Withdrawing a
  caller or changing the signing key is an operator action at the platform core, specified there.
- The ledger is renamed before the platform core's repository takes the name `core`, and the old address
  then stops redirecting to the ledger. Nothing is released and nothing deploys from it, but a clone
  needs its remote updated.
- The platform core cannot make a plugin verify tokens. A plugin that skips or misreads the check is open
  to any caller that reaches it, and the row-level security of the ledger's tables would serve a forged
  tenant as it serves a real one. The conformance kit is the defence, and the ledger runs it in its CI.
  The first plugin written in another language is where this risk grows.
- The ledger no longer holds credentials. A token is cheap to verify and needs no database read.
- Nothing is released, so the move costs no operator anything.

## Alternatives considered

- Keep one repository and one process, with the platform as a module of the ledger's host: leaves the
  two roles in one codebase, and the platform's work is needed either way.
- A router in the platform core as the only path: puts every call and every failure through one process,
  and the common forwarding libraries do not carry client-streaming or bidirectional calls. A proxy as a
  plugin stays a later option for callers that cannot discover their targets.
- The ledger accepting calls only from the platform core, over mutual TLS: holds only while every call
  passes through the platform core. Once plugins call each other, the network caller proves nothing about
  the tenant.
- Tokens that are never bound to a certificate: a token copied from a log or a trace could be replayed by
  any plugin that can reach the target, within its life. Only a caller that has no certificate gets an
  unbound token, with the shorter life, and that risk is accepted for it.
- Plugins that register themselves: needs a way to admit a plugin and to stop it taking another's name,
  before there is a second plugin to need it.
- A shared library for the token check in every repository: makes the library the contract, and the
  platform core is not written in the ledger's language.
- A database in the platform core now: there is nothing to keep that a file cannot hold, and a second
  database would need its own backup and restore.
