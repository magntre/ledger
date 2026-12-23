# 0027: The SDK calls the platform core with grpc-dotnet, from a project of its own

Status: accepted (2026-12-23)

## Context

ADR 0024 has the ledger write its token client and verifier in projects of their own, to become a .NET SDK.
The core publishes its key set over gRPC (`KeyService/GetKeys`), and its specification says that the
messages are in the proto files of its repository. `Magntre.Sdk.Tokens` has no package dependencies.

## Decision

- `Magntre.Sdk.Grpc` holds what the SDK needs to call the core, with grpc-dotnet: `Grpc.Net.Client`,
  `Google.Protobuf`, and `Grpc.Tools` at build time. `Magntre.Sdk.Tokens` keeps no packages.
- The server side of gRPC, when the SDK gets it, goes in a project of its own, so that a program which only
  calls takes no reference to ASP.NET Core.
- A proto file of the core that the SDK needs is copied into the project byte for byte. The project file
  records the core's commit and the file's SHA-256, which the build checks. The generated types are
  internal. The copy is part of the core's specification, not shared code in the sense of ADR 0024.
- Each fetch of the key set opens a connection of its own.
- An answer above 64 KiB, about 18 keys, is refused.

## Consequences

- A change of a proto file in the core reaches the ledger only when someone moves the copy. The build
  catches an edit of the copy, not a newer core.
- A fetch costs a TLS handshake, about one every five minutes. In return no fetch meets a connection that
  the core is closing, and the core's certificate and address are looked at anew each time.
- The build runs the native `protoc` that `Grpc.Tools` brings.
- `FetchAsync` sets no time limit of its own: the caller's token bounds it, and `RefreshingVerifier` gives each
  fetch 10 seconds. Every failure is an exception whose message holds the cause, and the verifier tries again
  after any of them.
- ADR 0025 expected that the ledger could not be run against the core until the core moved to a newer Go
  release. The core now serves on Go 1.27.5 (core ADR 0004), and the key set fetch has been run against it.
  A Go client still cannot connect to a .NET server until then.

## Alternatives considered

- gRPC in `Magntre.Sdk.Tokens`: a program that only verifies tokens would take gRPC with it.
- The call written by hand over `HttpClient`: one small message, but the ledger's own gRPC service needs the
  same packages.
- Downloading the proto files at build time, as the token test vectors are: the vectors are downloaded
  because they hold test tokens that must not be committed, and building the SDK should not need GitHub.
- One channel kept for all fetches: the core closes an idle connection after five minutes, about the time
  between two fetches.
