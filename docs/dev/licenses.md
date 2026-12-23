# Package licenses

Every NuGet package, direct or transitive, has a record here before it lands
in the repo (AGENTS.md: a new package needs a stated reason and a license
check). `packages.lock.json` pins the exact versions, so this list can be
checked against it.

## Approved licenses

Apache-2.0, MIT, BSD-2-Clause, BSD-3-Clause, ISC, PostgreSQL. Anything else,
including a commercial or source-available license, needs a decision first.

## How to check a package

Read the `<license>` element of the package's `.nuspec` in the NuGet cache
(an SPDX expression such as `MIT`). The `.nuspec` is the source of truth, not a
web page or a blog post.

## Version bumps

The dependency bot does not edit this file. Before merging a package bump,
the maintainer adds a commit to its branch that updates the Version column
below to match `packages.lock.json` and checks the license of every package
the bump newly brings in.

## Record

Direct packages carry a reason. Transitive packages are listed with the direct
package that brings them in.

| Package | Version | License | Why |
|---|---|---|---|
| `xunit.v3` | 4.0.4 | Apache-2.0 | Test framework, see ADR 0002 |
| `Microsoft.EntityFrameworkCore` | 11.0.1 | MIT | Database access with a global query filter and migrations, see ADR 0005 |
| `Microsoft.EntityFrameworkCore.Relational` | 11.0.1 | MIT | Named directly so that the persistence project and the projects that use it resolve the same version, which the Design package would otherwise raise for the first only |
| `Microsoft.EntityFrameworkCore.Design` | 11.0.1 | MIT | Design-time only (`PrivateAssets="all"`): `dotnet ef` builds migrations from the model, see ADR 0007 |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | 11.0.0 | PostgreSQL | The EF Core provider for Postgres, see ADR 0005 |
| `Grpc.Net.Client` | 2.85.0 | Apache-2.0 | The gRPC client of the SDK, see ADR 0027 |
| `Google.Protobuf` | 3.37.1 | BSD-3-Clause | The messages of the proto files |
| `Grpc.Tools` | 2.86.0 | Apache-2.0 | Build only (`PrivateAssets="all"`): generates code from the proto files, with a native `protoc` |
| `Grpc.AspNetCore.Server` | 2.85.0 | Apache-2.0 | The gRPC server side of the SDK (ADR 0028), and the stand-in core of its client tests |
| `dotnet-ef` (tool, `.config/dotnet-tools.json`) | 11.0.1 | MIT | Scaffolds migrations, run only through `./dev`; its version matches the Design package |

Transitive packages of `xunit.v3` (all checked in the `.nuspec`):

| Package | Version | License |
|---|---|---|
| `xunit.v3.assert`, `xunit.v3.common`, `xunit.v3.core.mtp-v2`, `xunit.v3.extensibility.core`, `xunit.v3.mtp-v2`, `xunit.v3.runner.common`, `xunit.v3.runner.inproc.console` | 4.0.4 | Apache-2.0 |
| `xunit.analyzers` | 2.4.0 | Apache-2.0 |
| `Microsoft.Testing.Platform`, `Microsoft.Testing.Platform.MSBuild`, `Microsoft.Testing.Extensions.Telemetry`, `Microsoft.Testing.Extensions.TrxReport.Abstractions` | 2.5.3 | MIT |
| `Microsoft.ApplicationInsights` | 2.23.0 | MIT |
| `Microsoft.Bcl.AsyncInterfaces` | 6.0.0 | MIT |
| `Microsoft.Win32.Registry`, `System.Security.AccessControl` | 5.0.0, 6.0.1 | MIT |

Transitive packages of the two database packages (all checked in the `.nuspec`):

| Package | Version | License |
|---|---|---|
| `Microsoft.EntityFrameworkCore.Abstractions`, `Microsoft.EntityFrameworkCore.Analyzers` | 11.0.1 | MIT |
| `Microsoft.Extensions.Caching.Memory`, `Microsoft.Extensions.DependencyInjection`, `Microsoft.Extensions.Logging` | 11.0.1 | MIT |
| `Npgsql` | 11.0.0 | PostgreSQL |

Transitive packages of the gRPC packages (all checked in the `.nuspec`):

| Package | Version | License |
|---|---|---|
| `Grpc.Core.Api`, `Grpc.Net.Common` | 2.85.0 | Apache-2.0 |

The server ships `Grpc.AspNetCore.Server`, `Grpc.Net.Client`, `Google.Protobuf` and the two packages above,
through the SDK projects it references.

Transitive packages of `Microsoft.EntityFrameworkCore.Design`, which never reach the server or the other projects (all checked in the `.nuspec`):

| Package | Version | License |
|---|---|---|
| `Humanizer.Core` | 3.0.10 | MIT |
| `Microsoft.Build.Framework`, `Microsoft.NET.StringTools` | 18.9.6 | MIT |
| `Microsoft.CodeAnalysis.Analyzers` | 5.9.0-1.26328.17 | MIT |
| `Microsoft.CodeAnalysis.Common`, `Microsoft.CodeAnalysis.CSharp`, `Microsoft.CodeAnalysis.CSharp.Workspaces`, `Microsoft.CodeAnalysis.Workspaces.Common`, `Microsoft.CodeAnalysis.Workspaces.MSBuild` | 5.9.0 | MIT |
| `Microsoft.Extensions.DependencyModel` | 11.0.1 | MIT |
| `Microsoft.VisualStudio.SolutionPersistence` | 1.0.52 | MIT |
| `Mono.TextTemplating` | 3.0.0 | MIT |
| `System.CodeDom` | 6.0.0 | MIT |
| `System.Composition`, `.AttributedModel`, `.Convention`, `.Hosting`, `.Runtime`, `.TypedParts` | 10.0.1 | MIT |

## Base images

The `Dockerfile` builds in `mcr.microsoft.com/dotnet/sdk` and runs the server in the chiseled
`mcr.microsoft.com/dotnet/aspnet` image. .NET is MIT. The runtime image also holds Ubuntu system packages under
their own licenses, GPL and LGPL among them. They are outside the list above: the repository distributes no image
(ADR 0031), and publishing one has to settle their notices first.

## Telemetry

The test platform brings a telemetry extension. It is switched off in the tool
container by `DOTNET_CLI_TELEMETRY_OPTOUT` and `TESTINGPLATFORM_TELEMETRY_OPTOUT`
in `compose.yaml`, and the first of them in the build stage of the `Dockerfile`. Outside these containers, set the same variables.
