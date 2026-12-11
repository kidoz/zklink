# Verify Native AOT consumers

Use .NET SDK **11.0.100**, the **.NET 10 runtime**, Python 3.12 or newer, and the host's native compiler:
Xcode Command Line Tools on macOS, Visual Studio's Desktop development with C++
workload on Windows, or Clang and zlib development headers on Linux.
See [Microsoft's native prerequisites](https://learn.microsoft.com/dotnet/core/deploying/native-aot/#prerequisites).

```sh
just aot-publish
```

The equivalent is `python3 dev/prepare-aot.py`; use `python` on Windows. An optional
argument selects the expected host RID: `linux-x64`, `linux-arm64`, `win-x64` or
`osx-arm64`. A mismatched host fails before publication. The command prints its
`artifacts/aot/run.*/native.json` path.

The default consumer target is `net10.0`. To publish and exercise `net11.0`
consumers, set `ZKLINK_AOT_TARGET_FRAMEWORK=net11.0`. For example, on macOS with
the portable Java fixture prerequisites below:

```sh
ZKLINK_AOT_TARGET_FRAMEWORK=net11.0 just aot-portable-check
```

The command packs and inspects local core and dependency-injection candidates at
the same source revision and version, then publishes two independent executables.
Each consumer framework compiles the package assets built for it; packages
published before the `net11.0` assets supply their `net10.0` assets instead.
When a shared core candidate is supplied, its original bytes are reused and DI
is packed separately from that source. `ZkLink.AotAnalysis` roots both libraries for
implementation analysis. `ZkLink.AotSmoke` calls representative public APIs without
broad roots or source-project references. Both use fresh package caches and source
mapping: both ZkLink packages resolve only from the candidate feed, while Microsoft
packages resolve from nuget.org. Generated dependency locks are restored again in
locked mode. Core and DI trim/AOT analyzers and publish warnings remain enabled.
These projects sit outside normal solution restore because publication requires
the fresh candidate feed and a target RID.

To verify an already published version, set `ZKLINK_AOT_PUBLISHED_VERSION`, for
example `ZKLINK_AOT_PUBLISHED_VERSION=1.1.1 just aot-check` on macOS/Linux. The
publisher downloads the core and DI packages from NuGet's public feed, checks their
shared source revision/version and records their package and compiler-input hashes.
`just aot-portable-check` supports the same setting. A manual Native AOT workflow
run can select `target_framework` and `published_version`. Published-package
checks record the package source revision separately from the test-harness revision.

Each secure native smoke case also starts a real DI host using `AddZkLink` and a
constructor-injected `IZooKeeperClientAccessor`. It checks access before startup
and after shutdown, 10,000 shared resolutions, synchronous/asynchronous scopes,
borrowed-client disposal, live node operations, and acknowledged shutdown with
independently observed ephemeral cleanup. Both the rooted analysis and unrooted
host consume the packed DI assembly whose compiler-input hash is recorded in
`native.json`. The scope is this documented host lifecycle, not arbitrary
application registrations or dependencies.

Evidence includes candidate/compiler-input hashes, native file format and
architecture, executable hashes, source inputs, SDK/host information, dependency
assets, locks and publish logs. Native outputs retain project and .NET runtime
licenses/notices. The command directly runs the rooted executable and smoke
identity probe, and rejects launching the intermediate managed DLL. The smoke
checks its running process image hash, RID and disabled dynamic-code capabilities.

## Run native operations against disposable servers

Windows and macOS CI use portable JVM fixtures. Install **Temurin JDK 25.0.5+8**
in addition to the native prerequisites above, then run from the repository root:

```sh
python dev/test-portable-aot.py
```

On macOS/Linux, `just aot-portable-check` runs the same command. It needs neither
Docker nor Bash nor the OpenSSL CLI. The pinned Gradle wrapper verifies separate
ZooKeeper 3.8.7 and 3.9.6 dependency graphs; JDK `keytool` generates disposable
certificates and PKCS12 stores. Each fixture starts three loopback voters and an
expired-certificate standalone control, using Java NIO and JSSE.

The runner checks exact runtime jar hashes, actual server patches and a
leader/two-follower role set before authenticated create/read/delete readiness.
It runs all twelve existing native TLS/mTLS cases, then repeats authenticated
readiness and stops its own JVMs. Private keys, passwords and server data stay
outside retained artifacts and are removed on success, failure or a handled
interruption. Runtime hashes, process/port records, public configuration,
certificate details, cleanup results and native logs live under
`artifacts/portable-aot/run.*/`; success requires `portable-result.json` to report
`passed: true`. A changed jar or fixture source is rejected. See the
[portable fixture project](../../tests/ZkLink.JavaEnsemble/README.md) for dependency
locks and verification metadata.

To reuse a matching native candidate with unchanged inputs:

```sh
python dev/test-portable-aot.py --native-manifest artifacts/aot/run.EXAMPLE/native.json
```

Linux CI retains the existing Docker fixture runner. Docker with Compose and
the OpenSSL CLI are required for this alternative:

```sh
just aot-check
```

This publishes a fresh candidate and directly runs it on every node of isolated
three-node ZooKeeper **3.8.7** and **3.9.6** ensembles, in TLS and mTLS modes:
twelve native live cases. To reuse a candidate whose recorded inputs are unchanged:

```sh
bash dev/test-native-aot.sh artifacts/aot/run.EXAMPLE/native.json
```

Each case checks CRUD, transactions, auxiliary queries, one-shot/persistent/
recursive watches, digest authorization and ACL identity separation. mTLS also
checks denial for a different client certificate. An existing opaque loopback
tunnel cuts and pauses the connection. Native assertions cover disconnected
request rejection, cancelled readiness waits, same-session recovery, protected
reads after digest replay, persistent/recursive gaps and later delivery, one-shot
invalidation, explicit removal, pre-send cancellation, acknowledged close and
server-observed ephemeral deletion. The tunnel does not inspect TLS records or
replay application writes.

The first node of each fixture also checks wrong server names, unknown roots,
expired certificates and TLS directed at a plaintext port. mTLS additionally
rejects a missing client certificate. Name/trust/expiry/plaintext controls require
a typed TLS failure. Missing-certificate checks use valid-certificate controls
before and after the rejection, plus fresh server evidence of an empty client
certificate chain; a timeout alone does not establish rejection. The disposable
PKI uses custom roots and explicit
revocation `NoCheck`; production defaults remain unchanged.

Each case has a 90-second application deadline and an outer 120-second process
guard. Every server's exact version and authenticated readiness are checked.
Cleanup retains logs, performs fresh authenticated probes, removes owned servers
and volumes, and deletes private PKI on success or failure. Keys and store
passwords remain outside retained artifacts; public evidence is scanned for leaks.

## Use externally managed disposable fixtures

On a target host without Docker, publish locally and set:

| Variable | Value |
| --- | --- |
| `ZKLINK_AOT_ENDPOINT` | One reachable secure endpoint |
| `ZKLINK_AOT_SERVER_VERSION` | Independently verified `3.8.7` or `3.9.6` |
| `ZKLINK_AOT_SECURITY_MODE` | `tls` or `mtls` |
| `ZKLINK_AOT_CERTIFICATE_DIRECTORY` | Private directory generated by the repository certificate script |
| `ZKLINK_USER`, `ZKLINK_PASSWORD` | Fresh disposable digest credentials |

Run `python dev/run-native-smoke.py <native.json>`. It verifies unchanged inputs
and executable identity before direct execution. With `--security-negatives`, also
set `ZKLINK_AOT_EXPIRED_ENDPOINT` and `ZKLINK_AOT_PLAINTEXT_ENDPOINT`. The external
fixture owner must verify server versions, protect PKI and handle server teardown.
`--native-check` only checks executable identity and makes no live operation claim.

## Evidence and remaining qualification

Inspect `native.json`, `package.json`, publish/direct-execution logs, per-server
`*-native.txt`, cleanup/readiness logs and `live-result.txt`. A matrix passes only
after all twelve native cases and cleanup complete.

The [Native AOT workflow](../../.github/workflows/native-aot.yml) defines publish,
rooted execution and smoke identity checks on all four RIDs. Live jobs use Docker
on Linux x64/arm64 and portable JVM fixtures on Windows x64/macOS arm64.
The [2026-10-29 verification run](https://github.com/kidoz/zklink/actions/runs/40830418800)
passed all eight jobs at commit `0cbf9cb3995b8c5ee5905613983023fa3a113a30`:

| Target | Packed native publication and direct execution | TLS/mTLS live cases | Live fixture |
| --- | --- | --- | --- |
| `linux-x64` | Passed | 12 passed | Docker |
| `linux-arm64` | Passed | 12 passed | Docker |
| `win-x64` | Passed | 12 passed | Portable JVM |
| `osx-arm64` | Passed | 12 passed | Portable JVM |

Downloaded artifacts were checked against their recorded package, symbol and
executable hashes. Both consumers publish without trim/AOT warnings; native
identity succeeds and managed execution is rejected. The live artifacts include
48 completed native cases, 64 final authenticated readiness probes, eight
missing-client-certificate rejection proofs and cleanup of all sixteen fixtures.
Each target covers both exact server versions and all three voters.

Local macOS arm64 execution also includes both fixture backends. The
[shared-candidate verification](https://github.com/kidoz/zklink/actions/runs/41239985235)
adds sent-request cancellation with an independently observed committed write,
an `Unknown` outcome and no replay to all 48 secure live cases. Five dedicated
online-revocation controls also pass on each native target. Those earlier runs
covered the core client. DI verification additionally requires the packed DI
compiler-input checks and native host lifecycle success marker described above.
Deployment-specific PKI, certificate rotation and full production qualification
remain separate from these native checks.

## DI verification for 1.0.2

[Run 42410311495](https://github.com/kidoz/zklink/actions/runs/42410311495) passes
all eight publication/live jobs against the public `ZkLink` and
`ZkLink.Extensions.DependencyInjection` **1.0.2** packages, using SDK **10.0.403**
and Microsoft.Extensions **10.0.14**. Their recorded package source is
`45bd4a0`; the verification harness is `c5f9ff5`.

Linux x64/arm64, Windows x64 and macOS arm64 each pass rooted and unrooted native
publication without trim/AOT warnings, direct executable identity checks and
managed-execution rejection. Each target passes twelve native DI lifecycle cases
across ZooKeeper **3.8.7 and 3.9.6**, TLS/mTLS and all three voters: **48 cases**
in total. Retained artifacts verify identical public core/DI package hashes and DI
compiler-input hashes across all targets, plus sixteen native executable hashes
and architecture headers.

The verified DI scope is the host lifecycle described above. These secure live
fixtures use private test PKI with `NoCheck`; the core has separate native online
revocation controls. Arbitrary application registrations/dependencies and full
production qualification remain outside this evidence.

[How-to guides](README.md) · [Documentation home](../README.md)
