# Development reference

## Build configuration

| Setting | Value | Source |
| --- | --- | --- |
| SDK | 11.0.100 with the .NET 10 runtime also installed, SDK roll-forward disabled | [global.json](../../global.json) |
| Target and language | Libraries and their server-free suites build `net10.0` and `net11.0`; samples, benchmarks, the package inspector and live suites build `net10.0`; C# 14 | [Directory.Build.props](../../Directory.Build.props) |
| Compiler policy | Nullable enabled; warnings as errors | [Directory.Build.props](../../Directory.Build.props) |
| Formatter | CSharpier 1.3.0 | [Local tool manifest](../../dotnet-tools.json) |
| Dependency versions | Central versions and per-project lock files | [Directory.Packages.props](../../Directory.Packages.props) |
| Test runner | Microsoft.Testing.Platform | [global.json](../../global.json) |
| Test stack | xUnit v3 and NSubstitute | [Directory.Packages.props](../../Directory.Packages.props) |
| Packaging | `IsPackable=false` by default; the three libraries under `src/` are packable and published at 1.2.0 | [Directory.Build.props](../../Directory.Build.props) |

### Dependency updates

Enable the Renovate GitHub App for this repository to receive weekly pull requests
for NuGet packages, pinned GitHub Actions and fixture image digests. The image
rule reads both versioned ZooKeeper environment files, the Compose fallback and
the .NET soak runtime pin. Digest updates preserve the selected version tags.
Validate configuration changes with `renovate-config-validator --strict .github/renovate.json`.
[Update configuration](../../.github/renovate.json)

## Commands

Commands run from the repository root. Optional arguments below use brackets as
notation; omit the brackets when invoking a command.

| Command | Effect |
| --- | --- |
| `just` | List recipes |
| `just tools` | Restore local .NET tools |
| `just restore` | Restore tools and solution dependencies |
| `just build [configuration]` | Build the solution; default `Release` |
| `just format` | Restore tools and format C# and project XML |
| `just format-check` | Restore tools and check formatting |
| `just check` | Check formatting and build; does not run tests |
| `just test <project> [framework]` | Run a selected test project in Release mode on `net10.0` (default) or `net11.0` |
| `bash dev/test-jute-oracle.sh` | Compare all implemented protocol/path fixtures using the Gradle wrapper; macOS/Linux, JDK 25, Python 3 |
| `bash dev/test-analyzers-package.sh` | Pack the local analyzer and verify clean/intentional-diagnostic package consumers |
| `just zk-check [version]` | Validate Compose configuration |
| `just zk-up [version]` | Start three nodes and wait up to 90 seconds for readiness |
| `just zk-status [version]` | Show health and host ports |
| `just zk-logs [version]` | Print server logs |
| `just zk-down [version]` | Remove the selected ensemble and its volumes |
| `just bench [args…]` | Run server-free protocol/framing benchmarks and retain raw results; requires pinned .NET SDK |
| `just bench-recovery [watches]` | Measure distinct-path persistent-watch recovery; accepts 10000 (default) or 100; requires pinned .NET, Docker/Compose and Python 3 |
| `just bench-watches [seconds]` | Measure live shared persistent-watch fan-out on both versions; requires pinned .NET, Docker/Compose and Python 3 |
| `just bench-live [seconds]` | Measure live get/set concurrency on both versions; requires pinned .NET, Docker/Compose and Python 3 |
| `just bench-allocations [output]` | Check measured allocation budgets; requires pinned .NET SDK |
| `just zk-soak [seconds] [seed]` | Run seeded churn/recovery and resource checks on both versions, default 120 seconds each; requires Docker, pinned .NET and Python 3 |
| `just zk-watch-pressure-faults` | Verify slow watch consumers, shared-buffer overflow and counter/capacity cleanup on both versions; requires Docker, pinned .NET and Python 3 |
| `just zk-peer-partition-faults` | Isolate leader and follower peer interfaces separately, verify election, majority progress and recovery on both versions; requires Docker/Compose gateway priority, pinned .NET and Python 3 |
| `just zk-partition-faults` | Verify each client traffic-loss direction independently, recovery or terminal local loss on both versions; requires Docker, pinned .NET and Python 3 |
| `just zk-quorum-faults` | Verify brief quorum recovery and longer-outage local loss on both versions; requires Docker, pinned .NET and Python 3 |
| `just zk-leader-faults` | Verify leader stop, replacement election, session/watch recovery and rollback on both versions; requires Docker, pinned .NET and Python 3 |
| `just zk-follower-faults` | Verify a real follower outage, same-session/watch recovery and rollback on both versions; requires Docker, pinned .NET and Python 3 |
| `just zk-security-matrix` | Verify client TLS/mTLS, rejection and secure recovery on both versions; requires Docker, .NET, OpenSSL and Python 3 |
| `just zk-authentication` | Verify required digest authentication and explicit unsupported-SASL failure on both versions; requires Docker, .NET, Bash and OpenSSL |
| `just zk-session-expiry` | Verify server-confirmed expiry, terminal watches and no session replacement or replay on both versions; requires Docker, pinned .NET, JDK and Python 3 |
| `just zk-ttl-matrix` | Verify single/atomic TTL creates with enabled and disabled servers on both versions |
| `just zk-operations-matrix` | Run live node/ACL/transaction/auxiliary/watch tests and examples on both versions; requires Docker, .NET, Bash and OpenSSL |
| `just zk-driver-matrix` | Run the fixture matrix plus managed session/auth/sync/close on each node; requires .NET and OpenSSL |
| `just zk-matrix` | Smoke-test both pinned versions with isolated projects, retained logs, and cleanup; requires Bash |

ZooKeeper recipes default to `3.9.6`; `3.8.7` is the other checked-in choice.
Definitions are in the [justfile](../../justfile).

## Test projects

| Project | Scope | External prerequisites |
| --- | --- | --- |
| [ZkLink.Tests](../../tests/ZkLink.Tests/ZkLink.Tests.csproj) | Endpoints, model ownership, create options, failure contracts | Pinned .NET SDK |
| [ZkLink.Analyzers.Tests](../../tests/ZkLink.Analyzers.Tests/ZkLink.Analyzers.Tests.csproj) | Roslyn source-pattern and diagnostic-ID tests | Pinned .NET SDK |
| [ZkLink.Analyzers.PackageSmoke](../../tests/ZkLink.Analyzers.PackageSmoke/ZkLink.Analyzers.PackageSmoke.csproj) | Clean/intentional-diagnostic consumers of the packed analyzer | Local package produced by `dev/test-analyzers-package.sh`; not in the solution |
| [ZkLink.Extensions.DependencyInjection.Tests](../../tests/ZkLink.Extensions.DependencyInjection.Tests/ZkLink.Extensions.DependencyInjection.Tests.csproj) | DI registration, real-host startup/shutdown and connection ownership | Pinned .NET SDK |
| [ZkLink.Protocol.Tests](../../tests/ZkLink.Protocol.Tests/ZkLink.Protocol.Tests.csproj) | Protocol/path fixtures, malformed input, virtual-time sessions/requests and loopback TLS/mTLS | Pinned .NET SDK |
| [ZkLink.IntegrationTests](../../tests/ZkLink.IntegrationTests/ZkLink.IntegrationTests.csproj) | Live node/ACL/transaction/auxiliary/watch operations, restoration, rollback, reply-loss, chroot and ephemeral lifecycle | Explicit pinned ensemble configuration; use `just zk-operations-matrix` |
| [ZkLink.FaultTests](../../tests/ZkLink.FaultTests/ZkLink.FaultTests.csproj) | Real follower/leader/quorum stops, leader/follower peer isolation, one-way client traffic loss, watch pressure and seeded soak, session/watch recovery or local loss, no replay and cleanup | Owned labeled fixtures; use `just zk-follower-faults` or `just zk-leader-faults`; quorum cases use `just zk-quorum-faults`; one-way traffic loss uses `just zk-partition-faults`; peer isolation uses `just zk-peer-partition-faults`; watch pressure uses `just zk-watch-pressure-faults`; seeded soak uses `just zk-soak` |
| [ZkLink.JavaOracle](../../tests/ZkLink.JavaOracle/README.md) | Optional Apache Java fixture generation and decoding of C# bytes | Gradle wrapper, JDK 25, Python 3, pinned .NET SDK, network access |

The public-contract, protocol and dependency-injection suites build `net10.0`
and `net11.0`. Run each of them once per framework with `--framework`: `dotnet test`
starts both frameworks at the same time, and the macOS revocation tests can only
use loopback port 8080. The public-contract and protocol suites need neither a ZooKeeper installation
nor Java. The integration project requires live configuration and fails when it
is absent. `just zk-operations-matrix` supplies isolated servers and verified
version settings, excluding TTL fixture tests. `just zk-ttl-matrix` selects the
TTL cases with explicit enabled/disabled configuration. Both use unique
namespaces and retain cleanup evidence.

## ZooKeeper fixture settings

[compose.yaml](../../compose.yaml) defines `zoo1`, `zoo2`, and `zoo3`. Each node
has container client port 2181, an authenticated readiness probe, and a loopback
host binding. Both versions use plaintext. Extended node types are explicitly disabled by
default; [compose.ttl.yaml](../../compose.ttl.yaml) enables them and shortens
cleanup scans for the TTL matrix.

| Version | Settings | Default Compose project | Default host ports |
| --- | --- | --- | --- |
| 3.8.7 | [Environment file](../../dev/zookeeper-3.8.7.env) | `zklink-zookeeper-3-8-7` | 22181, 22182, 22183 |
| 3.9.6 | [Environment file](../../dev/zookeeper-3.9.6.env) | `zklink-zookeeper-3-9-6` | 2181, 2182, 2183 |

| Variable | Meaning |
| --- | --- |
| `COMPOSE_PROJECT_NAME` | Isolates a manual ensemble's containers, network, and volumes |
| `ZOOKEEPER_PORT_1`, `ZOOKEEPER_PORT_2`, `ZOOKEEPER_PORT_3` | Override host client ports |
| `ZOOKEEPER_IMAGE` | Overrides the image for manual lifecycle commands; checked-in files pin exact versions and digests |

The matrix runner ignores inherited image overrides, allocates dynamic host
ports, and assigns unique project names. Its printed artifact directory contains
Docker versions, revision/working-tree details, resolved Compose settings,
startup and server logs, exact-version output, status, and cleanup logs. Operation
runs additionally retain SDK details, .NET results and per-node CRUD/transaction/auxiliary/watch sample output.
`ZKLINK_MATRIX_ARTIFACT_ROOT` selects the parent evidence directory.

## Repository layout

| Path | Contents |
| --- | --- |
| `src/ZkLink/` | Core library, XML API documentation, and API baselines |
| `src/ZkLink.Extensions.DependencyInjection/` | Optional host-owned DI registration and API baselines |
| `src/ZkLink.Analyzers/` | Optional Roslyn diagnostics, release tracking and analyzer-only package assets |
| `tests/` | Server-free/live .NET suites and optional Java oracle |
| `samples/ZkLink.Samples.Basic/` | Connect/auth/sync/close and authenticated CRUD/transactions/auxiliary queries with `--nodes` / `--transactions` / `--auxiliary` / `--watches` |
| `dev/` | Versioned server settings, health checks, and verification scripts |
| `docs/` | Tutorials, how-to guides, reference, and explanation |
| `.github/workflows/` | Separate build, server-free, live-operation and Java jobs |

[Reference](README.md) · [Documentation home](../README.md)
