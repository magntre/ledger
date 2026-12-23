# 0028: An incoming call is checked by middleware, and refusal log lines are limited

Status: accepted (2026-12-23)

## Context

ADR 0024 has the ledger accept no call that it cannot verify, and log and count each refusal. ADR 0027 gives the
server side of the SDK a project of its own. Anyone who can reach a listener can be refused, with no token at
all. The core's token specification now lets a verifier limit its refusal log lines, for each reason on its own
and to no fewer than one a second, if it then says how many it left out.

## Decision

- `Magntre.Sdk.AspNetCore` checks the token in ASP.NET Core middleware, not in a gRPC interceptor. A plugin
  calls `AddPlatformTokens`, `UsePlatformTls` on its listener and `UsePlatformTokens` on its application, and a
  service reads `TokenClaims()`.
- Every request of the application is checked, a route that is not gRPC included. There is no anonymous route.
- The method that the token must list is the name of the served gRPC method, not the path as sent, because
  routing ignores case. A request without a gRPC method ends as `METHOD_NOT_LISTED`.
- A request on a listener without `UsePlatformTls` is answered `INTERNAL` and not served. A host that does not
  call `UsePlatformTokens` does not start.
- A refusal is a response of headers only: the gRPC status, and the reason in `magntre-token-reason`. The
  core's token specification defines both, and what a caller may do after each reason.
- Every refusal with a reason is counted. The `INTERNAL` answer above is a fault of the host and is only logged.
- The log takes at most one line a second for each reason, and the next line for that reason says how many were
  left out. This replaces "logs and counts each refusal" of ADR 0024.
- A token is checked when a call starts. A plugin with a stream that outlives the token has to end it itself.
  The ledger has no streaming method.

## Consequences

- A request is refused before its message is read and parsed. A gRPC interceptor runs after that for a unary
  call, so a caller without a token could make the server parse messages up to the receive limit.
- grpc-dotnet writes no line of its own for a refusal, so the limit holds. ASP.NET Core's lines for every
  request are the host's to configure.
- Under many refusals the log does not name every refused caller. The counter still has every refusal.
- `UsePlatformTokens` has to be called. What a host puts in the pipeline before it runs unchecked, and a host
  that calls `UseRouting` after it has every call refused.
- Readiness, health probes and limits on connections, streams and request rates come with the listener.

## Alternatives considered

- A gRPC interceptor: registered with the services, so it cannot be forgotten. It runs after a unary message is
  read, leaves routes that are not gRPC open, needs all four call kinds overridden, and its refusals are
  exceptions that grpc-dotnet logs one by one.
- ASP.NET Core authentication with a fallback authorization policy: a second way for a host to declare a route
  anonymous, and more to get right for the same check.
- No limit on log lines: a caller without any credential decides how much the ledger logs.
- Ending a stream when its token expires: no method streams yet.
