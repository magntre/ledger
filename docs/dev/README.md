# Development tooling

Tools run in containers, never directly on the host. Use `./dev`:

    ./dev dotnet restore --locked-mode
    ./dev dotnet build --no-restore
    ./dev dotnet-db test --solution Magntre.Ledger.slnx --no-restore
    ./dev buf lint
    ./dev dotnet tool restore
    ./dev dotnet ef migrations add <Name> --project src/Magntre.Ledger.Persistence --output-dir Migrations

The tests run in Microsoft.Testing.Platform mode (set in `global.json`, see
ADR 0002). `--locked-mode` makes restore fail when `packages.lock.json` is out
of date. A test run that finds no tests fails. Package licenses are recorded in
[licenses.md](licenses.md).

`./dev <tool> [args...]` runs the `dotnet`, `dotnet-db` or `buf` service from
`compose.yaml` with `docker compose run --rm`. Arguments and the exit code pass through
unchanged. Requirements: Docker Engine 25 or later with the Compose plugin.

`./dev buf lint` lints the copy of the ledger's contract in `proto/` with the rules of `buf.yaml`. The copies of the platform core's `.proto` files (see Calls to the platform core) are linted in the
core's repository.

## CI

`.github/workflows/ci.yml` runs on every pull request and on every push to
`main`. Its `build` job does the locked restore, the build and the tests, all
through `./dev`, so CI uses the same container image tags as a local run. The
tags are not pinned by digest, so a new upstream build can make CI and a local
run differ. The workflow has read-only permissions and no secrets, and
`actions/checkout` is pinned to a commit in `ci.yml`. Change that pin
deliberately.

The `image` job runs the check of the image (see The image). It calls Docker itself, not through `./dev`,
and takes its images from the `Dockerfile` and `compose.yaml`.

The test step passes `--timeout 2m`. The whole run is meant to finish within two
minutes, so a test session still going at two minutes is hung. The step is
aborted and fails there, or about 30 s later when a test ignores cancellation
and the test host is killed, and not at the job's 15-minute limit. The output
names the test assembly that was running, not the test. Local runs have no
timeout.

The jobs are named `build` and `image`. Requiring them before a pull request can merge is a
branch protection setting in GitHub, not part of this repository. Every run
downloads the NuGet packages and the container images again, so runs are slower
than local ones.

CI has a time budget (see Database tests below), and every contributor waits
for CI and for the test run on every change. A change that adds noticeable time
to either (a database test, a wait or timeout a test runs into, a new step, a
slower restore) says in its pull request why it is worth it.

## The image

`sh scripts/image.sh` builds the image from the `Dockerfile` and checks it (ADR 0031). It needs Docker on the
host and runs nothing else there. It starts a PostgreSQL of the tag in `compose.yaml` with TLS, on a network
with no way out, makes throwaway certificates with the `openssl` of the build stage's SDK image, runs `migrate`,
`check` and `serve` from the image, and removes what it made. It reads the role and database statements from the
image's own `migrate --help`. From the operator page `docs/operations/serve-setup.md` it takes the `sh` block
under the Certificates heading, and the `chmod` and `sudo` lines and the `ini` block under each of the Migrate
the database and Run serve headings, so a change of those is checked here. It changes only the database's and the core's host names and the ledger's
own, and makes the database's certificate, the secret and the password files itself.

CI runs it as the job `image`, beside `build`. Dependabot moves the digests in the `Dockerfile`.

## Token test vectors

`Magntre.Sdk.Tokens` follows the token specification of `magntre/core`, and its tests run
every case of the vectors published there. They are not committed here: they are full of
test tokens, which the maintainer's check for secrets before a commit refuses. Building
`Magntre.Sdk.Tokens.Tests` downloads them from GitHub into `obj/vectors/<commit>/` and
checks their SHA-256 on every build. A file that does not match is deleted and the build
fails, so the next build fetches it again. So a first build, which includes every CI run,
needs `raw.githubusercontent.com` as well as nuget.org. The download is about 1.2 MB.

The commit and the two hashes are in the test project file. A change of the specification
or of its vectors reaches this repository only when they are moved, together with the
number of cases that the tests expect.

## TLS rules

.NET cannot set the TLS key exchange group, so `PlatformTls.Load()` gives it to OpenSSL at run
time (ADR 0026). It reaches every TLS connection of the process, has to run before any of them,
and the TLS profiles of the SDK refuse to be made without it.

`TlsClientProfile.Options(host)` gives the options of a call to a server that an authority vouches for.
`TlsClientProfile.Exactly(server, refused)` gives those of a handshake that passes only when the server presents
exactly that certificate. It offers HTTP/2, sends no certificate and no server name, and checks no name,
authority or date, so it is for asking whether one's own server is up, as `status` does, and never for a call.
`refused` runs during the handshake when another certificate is presented, before the handshake fails.

`tests/Magntre.Sdk.Tls.Tests` calls it from a module initializer. The token test project never
calls it, and `UnrestrictedTlsTests` relies on that to show that no profile is made without it.
A change of the group cannot be undone in a process, so tests with and without the load are in
different projects. One test there applies a setting that allows a second group, to show that the
check refuses it, so no other test in that project may depend on the group. Weaker peers are
`openssl s_client` and `s_server` from the SDK image, which the setting does not reach.

`Magntre.Ledger.Server` calls it from a module initializer too (`TlsStartup`), so its test process
is restricted as soon as a test touches the server. `DatabaseTlsTests` runs `check` against a
loopback listener and reads the groups in the ClientHello, with no Postgres. When the load fails,
`serve`, `migrate`, `check` and `status` are refused before they connect. `ServerProcessTests` shows that for the
built program, run as a process with an OpenSSL configuration that leaves it no cipher.

## The ledger's contract

`proto/` and `docs/plugins/` are copies of
[`magntre/contract-ledger`](https://github.com/magntre/contract-ledger) (ADR 0048). Do not edit them: change the
contract there first. To take a newer one, write each file from a checkout of that repository with
`git show <commit>:<path>`, and move `ContractCommit` and each `Sha256` in
`tests/Magntre.Ledger.Server.Tests/Magntre.Ledger.Server.Tests.csproj`. The build of that project fails when a copy
does not match its hash, or when `proto/` or `docs/plugins/` holds a file that is not in the list.

## Calls to the platform core

`src/Magntre.Sdk.Grpc/Protos/` holds copies of the core's proto files (ADR 0027). Do not edit them.
To take a newer one, write it from a checkout of the core with `git show <commit>:<path>`, so that
the bytes and the commit come from one place, and move that file's `Commit` and `Sha256` in the
project file. Each file has its own. The build fails when a copy does not match its hash.

`tests/Magntre.Sdk.Grpc.Tests` answers the calls with a stand-in core of its own, so CI neither
builds nor needs the real one. Run the key set fetch and a registration against the real core by hand when a
copy moves, or when `CoreKeyClient`, `CoreRegistryClient`, `CoreConnection`, `CallerSecret` or the TLS rules
change:

1. Build the core's image with `docker build` from a checkout of `magntre/core` at the newest
   `Commit` in the project file or newer, and name that commit in the pull request.
2. In a Docker volume, make the certificates and the configuration that the core's operator page
   describes: `issuer` is `core.example`, the server certificate names `core`, and its CA's
   certificate is `server-ca.pem`. Its target is `ledger`, with the scopes of ADR 0032, registered by a
   caller that authenticates with a secret, written to `registrar.secret`.
3. Run the image on a Docker network of its own, with the name `core` and port 8443.
4. Save the program below as `TestResults/probe/probe.cs` (git ignores the folder), then publish it
   and run it on that network:

       ./dev dotnet publish TestResults/probe/probe.cs -o TestResults/probe/out
       docker run --rm --network <network> -v "$PWD/TestResults/probe/out":/probe:ro \
           -v <volume>:/pki:ro mcr.microsoft.com/dotnet/sdk:11.0 dotnet /probe/probe.dll

   The run has passed when it prints `registered` and `ready: True`. Otherwise it prints why each call failed.
5. Passed or not, remove the container, the volume and the network.

```csharp
#:project ../../src/Magntre.Sdk.Grpc/Magntre.Sdk.Grpc.csproj
#:property PublishAot=false
using System.Security.Cryptography.X509Certificates;
using Magntre.Sdk.Grpc;
using Magntre.Sdk.Tokens;

if (!OperatingSystem.IsLinux())
{
    return 1;
}

PlatformTls.Load();
X509Certificate2Collection authorities = [X509CertificateLoader.LoadCertificateFromFile("/pki/server-ca.pem")];
if (!CallerSecret.TryParse(File.ReadAllText("/pki/registrar.secret"), out var secret))
{
    return 1;
}

var registry = new CoreRegistryClient("core", 8443, authorities, secret, "ledger", [new TargetScope("ledger.read", [])]);
var ignored = await registry.RegisterAsync(CancellationToken.None);
Console.WriteLine($"registered, ignored scopes: {ignored.Count}");

var client = new CoreKeyClient("core", 8443, authorities);
var verifier = new RefreshingVerifier(
    new TokenVerifier("core.example", "ledger", TimeProvider.System),
    client.FetchAsync,
    failure => Console.WriteLine(failure.Message));

using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
var running = verifier.RunAsync(limit.Token);
while (!verifier.IsReady && !limit.IsCancellationRequested)
{
    await Task.Delay(100);
}

Console.WriteLine($"ready: {verifier.IsReady}");
return verifier.IsReady ? 0 : 1;
```

## Database tests

Tests are unit tests wherever that is possible. A test that connects to Postgres
is the last resort, for what no other test can show: row-level security,
triggers, grants, constraints and the catalog. Logic that can be reached without
a connection gets a unit test, even when the database also enforces it.

Tests that need Postgres run with `./dev dotnet-db`, which is the `dotnet`
service plus a `postgres` service (Postgres 19) from `compose.yaml`. The tool
waits until Postgres is healthy, so the first run is slower and later runs are
not. Restore, build and the other commands use plain `./dev dotnet` and never
start Postgres.

- The test database is for development only. It has no password (`trust`
  authentication), no published port and no persistent data: the data directory
  is in memory, so stopping it throws everything away. Only `postgres` and
  `dotnet-db` are on its network (`db`), which has no route to the internet, and
  a service added later must not join it unless it is a test tool.
- `docker compose run` leaves Postgres running when the command ends. Stop it
  with `docker compose -f compose.yaml down`.
- The connection string reaches the tests in `MAGNTRE_TEST_DATABASE`, set by
  the `dotnet-db` service. A database test fails, never skips, when it is
  missing, so a run without a database cannot pass.
- The image creates `postgres` as a superuser, and a superuser ignores
  row-level security. A test of tenant isolation or of a role's rights connects
  as the server role and never as `postgres`, except the one test that shows the
  query filter alone (ADR 0005), which needs a connection that row-level
  security does not apply to and asserts that the connection is a superuser.
- Test classes run in parallel (ADR 0002), so a class that writes uses its own
  throwaway database, with a unique name, and never shares one. `TestCluster`
  (an assembly fixture) creates the roles `magntre_migrator` and
  `magntre_server` if they are missing, makes one template database owned by
  the migration role, and builds the schema in it once with EF's `Migrate`,
  connected as that role. Each test class then clones the template
  (`ClonedDatabase`), which takes milliseconds, and drops its clone at the end.
  The roles and the template database are created with the statements that
  `migrate --help` prints for the operator (`OperatorSetup`), so on a fresh cluster
  every database test run executes the printed set-up. A test never changes them; a test that needs
  a role the shared ones are not creates its own throwaway role.
- The whole CI run is meant to finish within two minutes, so a database test
  must be cheap to set up.

## Migrations

Each pull request that changes the model adds a migration (ADR 0007). They are
scaffolded with the `dotnet-ef` tool pinned in `.config/dotnet-tools.json`,
which runs only through `./dev`: run `./dev dotnet tool restore` once (each `./dev` run is a fresh container, so
the `dotnet-home` volume keeps the tool restore between runs), then `ef migrations add`. The tool's
version matches the `Microsoft.EntityFrameworkCore.Design` package, which is
design-time only and never reaches the server.

- The `dotnet-ef` tool is a development tool. Its own packages are outside the
  lock files and NuGet audit, and it never runs in CI or in the server.
- Edit the scaffolded migration by hand to add what EF cannot model (policies,
  functions, grants), and remove its `Down` method: there is no schema downgrade
  (ADR 0007).
- Generated migration class names contain underscores, and the generated builder
  calls pass constant arrays, so `CA1707` and `CA1861` are off for files under
  `Migrations/` only, in `.editorconfig`. Everything else in them is
  still analysed.
- `ModelTests` fails when the model has a change that no migration covers, and
  `SchemaCatalogTests` checks the database the migrations build: forced
  row-level security and a tenant policy on every table, no `SECURITY DEFINER`
  function, the server role's exact privileges, and that it owns nothing and is a
  member of no other role. A new table is covered by these without a new test; a
  new privilege for the server role is a deliberate change to the allow-list in
  `ServerRole_HasExactlyTheAllowedTablePrivileges`.
- EF skips the transaction for a `SaveChanges` that runs a single statement, and
  then no tenant is set and the database raises. Persistence code always opens
  its own transaction, through `LedgerDbContext.InTenantTransactionAsync`, as
  `LedgerStore` does. The helper clears the change tracker when it ends, so a failed
  save is not sent again by the next one.

## The help

The executable documents itself: what an operator reads when running a command is
`Magntre.Ledger.Server --help`, `migrate --help` and `check --help` (ADR 0014). The pages
are plain text files in `src/Magntre.Ledger.Server/Help/`, embedded in the executable at
build time. A `{{name}}` in a page is filled in when it is printed, with a variable
name, the default timeout or the table of exit codes, taken from the code. A change to a
command, an environment variable, an exit code or a step of the upgrade updates the pages
in the same pull request. Names and exit codes are checked by tests; the prose is not,
and is read in review.

The help also prints the address of the authentication guide, a constant in
`OperatorDocs.cs` that a test checks against the file in `docs/operations/`.

## The operator pages

The setup recipes are markdown in `docs/operations/`, published on a documentation site
that a separate repository builds every day from this one's `main` (ADR 0015). The help
is the offline reference and the pages hold only what is too long for it, so a fact is
in one place. The site's rules are the page contract in `docs/page-contract.md` of that
repository (`magntre/magntre.github.io`), and `OperatorDocsTests` applies the same
rules to this folder. A page that breaks them fails the pull request here, and the
docs repository's validator is the authority if the two differ.

- A page that is renamed or moved needs a redirect in the docs repository, and the
  address the help prints must keep working.
- A recipe is checked by hand against a throwaway PostgreSQL with TLS and SCRAM, and
  the page names the versions it was checked with. A test fails when the PostgreSQL
  major or the Npgsql version it names is not the build's, which is the cue to check the
  recipe again.

## Running migrate

The server project is the one executable. Against the throwaway development database it needs a role and a database
that follow ADR 0007: run the statements that `migrate --help` prints, with your
database name in place of `<database>`, for example through `docker compose -f compose.yaml exec postgres psql -U postgres`
(the tests may have created the role already). The `dotnet-db` service passes
`MAGNTRE_MIGRATOR_CONNECTION` and `MAGNTRE_MIGRATOR_STATEMENT_TIMEOUT` (seconds, optional)
through from the host environment, and a `.env`
file next to `compose.yaml` is ignored by git for that purpose:

    MAGNTRE_INSECURE_DATABASE_CONNECTION=1 \
    MAGNTRE_MIGRATOR_CONNECTION='Host=postgres;Database=<name>;Username=magntre_migrator;SSL Mode=Disable' \
      ./dev dotnet-db run --project src/Magntre.Ledger.Server -- migrate

The string has no password: it comes from a password file (`PGPASSFILE`, or the
default pgpass location). The development database trusts connections from the
compose network, so it needs none; against any other database, run the command
where that file is readable. TLS with certificate verification (`SSL Mode=VerifyFull`)
is required and any other `SSL Mode` is refused (ADR 0016); `MAGNTRE_INSECURE_DATABASE_CONNECTION=1`
and the `SSL Mode=Disable` above are for this throwaway database only, and the command prints a
warning when it runs that way. The `dotnet-db` service passes the variable through from the host
environment like the others. The environment and the exit codes are in the help
(`migrate --help`) and in ADR 0007.

## Running check

`check` is the server's start-up check, run on its own: it confirms that the server's
role is as required (it owns nothing and has no special attribute), that the
migrations in the database are exactly the ones in this build, that row-level
security and the tenant policy are in place on every table, and that the eleven
journal and lock triggers are present, enabled and unchanged. It changes nothing.
The connection string is `MAGNTRE_SERVER_CONNECTION`, with the same rules as the
migration string (no password, TLS with certificate verification required), and the
command refuses to run while any `MAGNTRE_MIGRATOR_*` variable is set and not blank.

    MAGNTRE_INSECURE_DATABASE_CONNECTION=1 \
    MAGNTRE_SERVER_CONNECTION='Host=postgres;Database=<name>;Username=magntre_server;SSL Mode=Disable' \
      ./dev dotnet-db run --project src/Magntre.Ledger.Server -- check

The `dotnet-db` service passes `MAGNTRE_SERVER_CONNECTION` through from the host
environment, as it does the migration variables, so a `check` run with
`MAGNTRE_MIGRATOR_CONNECTION` exported is refused. The exit codes are in the help
(`check --help`) and in ADR 0007.

## Running serve

`serve` needs a database that passes `check`, a platform core, and certificates from the three certificate
authorities of the platform. Its variables, files and exit codes are in the help (`serve --help`) and in ADR 0029.

Its tests run without any of them. `ServeCommandTests` goes through the command line with a fake database check
and a fake host. `ServeHostTests` starts the real host on a port of its own, with certificates made by the test
and stand-ins for the key set fetch and the registration.

Run it by hand against the core when the host, its limits, `CoreKeyClient`, `CoreRegistryClient`,
`CoreConnection` or the scopes change: the core, its certificates and `registrar.secret` as under Calls to the
platform core, with a second CA for the ledger's certificate, and a PostgreSQL with the roles, the database and
`migrate` run. `MAGNTRE_TARGET_NAME` is `ledger`. The run has passed when the server logs that the core accepted
the registration, the core logs that the target registered, and a call without a token is refused as
`MISSING_TOKEN`.

## Build policy

Set in `Directory.Build.props` and `.editorconfig`, for every project:

- Warnings are errors, including the .NET analyzers at `latest-recommended` and
  the code style rules in `.editorconfig` (`EnforceCodeStyleInBuild`).
- Integer arithmetic in this repository's own code is checked: overflow throws
  instead of wrapping. This matters for money kept as `Int128` minor units.
  Framework code keeps its own behaviour.
- NuGet audit checks every package, transitive ones included, against the known
  vulnerability list at restore, so a vulnerable version fails the build. It
  needs network access to nuget.org.
- Test projects may use underscores in test names (CA1707 is off under `tests/`).
- Calls to `CurrencyCode.Parse(string)` and `CurrencyCode.TryParse(string, out
  CurrencyCode)` are exempt from CA1305, because the type ignores the culture.
  Both are named in `.editorconfig`; no other member is exempt.
- `BuildPolicyTests` fails if the shared overflow setting in
  `Directory.Build.props` is removed or turned off. A project can still override
  it for itself, so `MoneyTests` checks that adding past the largest amount
  throws.
- `DomainDependencyTests` fails if `Magntre.Ledger` depends on any NuGet package
  or any other project, read from its lock file so that an unused reference is
  caught too (ADR 0005: the domain stays free of database libraries). A
  legitimate exception means changing the test, in review.
- `NoFloatingPointTests` fails if any type in `Magntre.Ledger` or
  `Magntre.Ledger.Persistence`, public or not, has
  `float`, `double`, `decimal`, `Half` or `NFloat` in a field, property, method
  return or parameter, in a base type or in an implemented interface, including
  inside generic, array and by-reference types. It does not see method bodies,
  so review still covers those. A legitimate exception means changing the
  test, in review.

## Things to know

- **Paths are relative to the repository root.** The container always starts in
  `/work`, which is the repo root, whatever directory `./dev` is run from.
- **`./dev`, `compose.yaml`, `.git`, `.claude` and `.review` are read-only
  inside the containers** (`./dev` creates the last two if they are missing).
  The host runs or trusts them, so code that runs in a container should not be
  able to change them. `./dev` also names the compose file explicitly, so a
  `compose.override.yaml` is never loaded, and it rejects a first argument that
  starts with `-`, so options of `docker compose run` cannot be passed in. This
  is hardening, not a sandbox:
  build code can still write other files that the host later runs, such as
  `Directory.Build.props`, `NuGet.config` or IDE task files. Only build code
  you trust.
- **The containers run as root.** On macOS, files they create in the repo still
  belong to your user. On Linux they would belong to root; mapping the user is
  deferred until that is a real problem. If root-owned `bin/` or `obj/` folders
  get in the way, remove them with `sudo`, and that is the signal to add the
  mapping.
- **Concurrent runs share `obj/`, `bin/` and the NuGet cache**, exactly as two
  `dotnet` commands on the host would. Do not run two builds of the same
  project at once.
- **The NuGet cache** lives in the `nuget-cache` volume. Reset it with
  `docker compose -f compose.yaml down --volumes`.
- **The image tags in `compose.yaml` are not pinned by digest** (`sdk:11.0`, `buf:1.76`,
  `postgres:19.0`). The base images in the `Dockerfile` are.
