# Changelog

All notable changes to this project will be documented in this file.

ZkLink is in initial development. The initial core release was **0.1.0**.
Release verification covers the documented scenarios and does not establish
broader security, Native AOT or production qualification. See
[README.md](README.md) for the current status and verified scope.

## [Unreleased]

## [1.4.0] - 2026-12-12

### Added

- Ship `net11.0` assemblies for `ZkLink` and `ZkLink.Extensions.DependencyInjection`
  next to the `net10.0` ones. .NET 11 applications now use assemblies compiled
  for .NET 11. `net10.0` remains the baseline and the language version is still
  C# 14. On `net11.0` the dependency-injection package depends only on the
  health-check abstractions, because .NET 11 provides the dependency-injection
  and hosting abstractions in its shared framework.

### Changed

- Build the public-contract, protocol and dependency-injection suites for
  `net10.0` and `net11.0`. Run each of them once per framework with
  `--framework`, or pass `net11.0` as the second argument to `just test`. A bare
  `dotnet test` starts both frameworks at once, and the macOS revocation tests
  can only use loopback port 8080.

### Fixed

- Verify an already published version with `dev/prepare-aot.py` again. It failed
  with an unbound variable.

- Keep a replacement watch registration when the last active handle requests
  removal in `Local` or `ServerConfirmed` mode. The driver defers server removal
  until the pending registration takes ownership or fails, so the replacement
  watch is not removed.

- Deliver buffered reconnect gaps before publishing `Connected`. If gap delivery
  exhausts the event budget, the session faults without reporting readiness and
  readers receive the terminal outcome.

- Run TLS credential-provider cancellation callbacks in an isolated cancellation
  path. A throwing callback no longer escapes the connection attempt or exposes
  provider diagnostics, and the provider slot stays occupied until the callback
  completes.

- Dispose the session manager even when aborting an initial connection fails.

## [1.3.0] - 2026-11-24

### Added

- Count inbound frames whose declared length exceeds `MaxFrameBytes` in the
  untagged `zklink.protocol.oversized_frames` counter.

- Count sessions that end `Faulted` in `zklink.session.faults`, tagged by the
  finite cause `Protocol`, `Connection`, `Overflow` or `Unexpected`. An
  unexpected session-loop failure is now visible without exporting exception
  type or text.

- Document the exceptions each public client method can throw.

- Publish advisory bucket boundaries, from 0.5 ms to 30 s, on the five duration
  histograms for consumers that honor `InstrumentAdvice`.

### Changed

- Treat an inbound frame longer than `MaxFrameBytes` as transport loss instead
  of a protocol fault. The session reconnects with the same identity and
  in-flight requests complete with `Unknown`. Raise `MaxFrameBytes` or request
  smaller results; retrying the same read disconnects the session again.

- Finish graceful host shutdown in `ZkLink.Extensions.DependencyInjection` when
  the session is not connected or the server does not acknowledge the close. The
  host records the unacknowledged outcome as a trace warning and releases the
  connection; session ephemerals may remain until the server expires the
  session. Cancelling the stop token and other close failures still propagate.

- Record `SessionExpired` (`-112`) as the terminal error code when the server
  rejects the handshake of a resumed session. An initial handshake rejection
  still reports no expiry.

- Clear each inbound frame once its reply is handled, so znode data does not
  remain in memory after the call completes.

- Categorize a connection-attempt deadline as `Timeout` instead of
  `Connection`, a TLS failure that raced that deadline as `Tls` instead of
  `Cancelled`, and a reply carrying a server error code as `Server` instead of
  `Other` in lifecycle and operation traces.

- Describe the three `WatchRemoved` event kinds as reserved. The supported
  ZooKeeper 3.8.7 and 3.9.6 servers do not send them; server-confirmed removal
  is reported by `RemoveAsync`.

- Validate core and DI packages against the published 1.2.0 baseline and record
  the core API released through 1.2.0 in `PublicAPI.Shipped.txt`. The analyzer
  release tracking now lists the rules shipped in 1.0.1 and 1.1.0.

- Require each release tag to point to a commit contained in `main`.

### Fixed

- Point the install instructions at the published 1.2.0 packages and regenerate
  the third-party notices from the tracked lock files.

- Update the outstanding-request gauge as soon as an unsent close is frozen,
  instead of at the next scheduler change.

- Refresh stale documentation: the hosted evidence for the fault, expiry and
  security matrices, command tables, navigation footers, the benchmark case
  count and the reference index.

## [1.2.0] - 2026-11-20

### Added

- Report a safe category when a TLS credentials provider fails through
  `ZooKeeperConnectionException.ProviderFailureReason`. The category
  distinguishes a callback exception, a null return, a canceled wait and an
  earlier invocation that is still running, while the TLS failure reason
  remains `ProviderFailed`.

### Changed

- Space DI session replacements under the `Recreate` terminal policy with
  cancellable full jitter. The initial cap is 100 milliseconds; it doubles for
  short-lived sessions up to two seconds and resets after a session lasts at
  least two seconds. Shutdown cancels the delay.

### Fixed

- Fail only the matched application request when a success reply body is
  invalid, leaving the session and queued requests available. The call reports
  `ZooKeeperProtocolException` with outcome `Unknown`. A close acknowledgment
  still requires an empty body; trailing data faults the session and leaves
  the close unacknowledged.

- Publish a safe terminal fault when the session loop fails with an unexpected
  exception instead of ending without notifying callers or completing cleanup.

## [1.1.1] - 2026-11-18

### Fixed

- Recognize declared `_` variables through the operation model, so the
  unobserved-call analyzer no longer treats a real variable named `_` as a
  discard.

- Resolve cancellation-token availability through enclosing methods. `ZKL0005`
  respects lambda and local-function parameters and does not inherit a token
  across a `static` lambda boundary.

- Retry the same session when the connection is interrupted during
  authentication replay instead of failing it as an unexpected notification.

- Keep close continuations off the caller's synchronization context so
  `CloseAsync` completes when the caller blocks on that context.

## [1.1.0] - 2026-11-18

### Added

- Supply a new client certificate and trust roots together on each endpoint
  attempt with `ZooKeeperTlsOptions.RequiredWithProvider`. Connection failures
  report available TLS and socket failure categories.

- Configure the host-owned client at startup through an `AddZkLink` factory.
  `ZkLinkHealthCheck` reports readiness, and an explicit terminal policy can
  request host shutdown or create a new session.

- Warn when a caller directly discards the result of `SubscribeStateChanges()`
  (analyzer rule ZKL0007).

- Expose `zklink.protocol.rejected_replies` to count matched replies rejected
  for an invalid body, including late replies drained after caller cancellation.

- Verify installed packages in .NET 11 applications alongside .NET 10.
  Development builds now use SDK 11.0.100.

### Fixed

- Keep credential-bearing options private to the hosted registration.
  Applications that previously resolved `ZooKeeperClientOptions` directly from
  the service provider must register their own instance.

- Capture each caller-supplied transaction and ACL entry once. Request failure
  messages now include the operation, outcome and available server error code.

- Isolate slow state subscribers. When a subscription fills its queue, its
  reader receives the buffered transitions followed by
  `ZooKeeperEventOverflowException`. The session, watches, and other state
  subscribers continue running.

- Keep the session connected when a watch removal acknowledgment contains
  trailing data. Explicit removal reports `ZooKeeperProtocolException` with
  outcome `Unknown`. Background cleanup retains the unconfirmed removal for
  an explicit retry.

- Keep the session connected when a one-shot watched read or `AddWatchAsync`
  receives a malformed body in a matched success reply. The call reports
  `ZooKeeperProtocolException` with outcome `Unknown`. The driver schedules
  cleanup for an unclaimed watch and preserves any other handle sharing the
  registration.

- Keep the session connected when a standalone `CreateAsync`, `SetDataAsync`,
  `SetAclAsync`, or `DeleteAsync` receives an invalid body in a matched success
  reply. The call reports `RequestOutcome.Unknown` because the server may already
  have applied the write. The driver never replays it.

- Fail `MultiAsync` and `MultiReadAsync` with `ZooKeeperProtocolException` when
  a matched success reply contains an invalid member or terminator. A write
  transaction may have committed, so its outcome is `Unknown` and the driver
  never replays it. Queued requests can continue on the same connection. An
  explicit session-expiry error still ends the session.

- Keep watches active when a node notification carries a missing, invalid, or
  out-of-chroot path. The driver counts the rejected notification and continues
  processing events, including during watch restoration.

- Keep the session connected when `SyncAsync`, an unwatched node read (`ExistsAsync`,
  `GetDataAsync`, `GetChildrenAsync`, `GetAclAsync`) or an auxiliary query
  (`GetEphemeralsAsync`, `GetAllChildrenNumberAsync`, `WhoAmIAsync`) receives
  a matched success reply with an invalid body. The call fails with
  `ZooKeeperProtocolException` and outcome `Unknown`.

- Accept server-negotiated session timeouts from 100 milliseconds through one
  hour, inclusive. Other positive values trigger endpoint failover during initial
  connection and session recovery.
- Try the next endpoint after an invalid ZooKeeper handshake during initial
  connection or recovery of an existing session.
- Reject requests whose encoded length differs from the byte reservation before
  assigning an xid or sending the frame. This covers transaction and ACL lists
  that change during submission.
- Preserve replacement watches when an older handle requests removal. Repeating
  a successful server-confirmed removal returns the original disposition.
- Bind the hosted connection to the options passed to `AddZkLink` regardless of
  later options registrations.
- Retain an earlier TLS failure when a later resolved address times out.
- Share the remaining endpoint deadline across resolved addresses so a stalled
  TCP or TLS connection leaves time to try the next address.
- Restrict unsafe plaintext digest authentication in the core to literal loopback
  endpoints, rejecting DNS names (including localhost), remote and mixed lists.
- Align recursive-watch matching with the existing routing rule excluding
  child-list notifications.

### Changed

- Decode replies to previously encoded requests without measuring their request
  bodies again. This also applies to authentication and watch restoration replies.
- Send each ZooKeeper frame in one stream write, including handshakes, requests,
  heartbeats, authentication, watch restoration and close.
- Apply digest transport policy and credential size limits to a single captured
  authentication list.
- Perform transport writes outside the session lock after the writer takes
  ownership of the encoded packet.
- Keep isolated-soak maintenance connections behind an owned loopback relay to
  the verified leader, preserving plaintext-digest restrictions and cleanup.
- Consolidate current capability and Native AOT claims and preserve superseded
  release evidence in historical records.

## [1.0.3] - 2026-11-07

### Fixed

- Synchronize election cleanup reads after other participants close, preventing
  stale candidate listings from being mistaken for leftover ephemeral nodes.

### Added

- Verify packed `ZkLink` and `ZkLink.Extensions.DependencyInjection` hosts under
  Native AOT on Linux x64/arm64, Windows x64 and macOS arm64. Rooted analysis and
  an unrooted DI host run 48 secure lifecycle cases across ZooKeeper 3.8.7 and 3.9.6.

### Changed

- Enable trim and Native AOT analyzers for the dependency-injection package.
- Require a scheduler owner when constructing pending requests, simplifying
  cancellation and timeout callback state.

## [1.0.2] - 2026-11-07

### Fixed

- Preserve the watch-restoration watermark across interrupted attempts, committing
  reply progress only after every reset batch succeeds. One-shot data and child
  invalidations remain eligible for delivery when later batches must be retried.
- Include authentication and accepted-session retries in the initial connection
  deadline, and preserve TLS failure classification across later socket failures.
- Withdraw canceled and expired queued requests before transmission, and measure
  recovery deadlines from the oldest unanswered application or maintenance request.
- Finalize session failures before stopping the transport and recheck inbound
  activity before committing a heartbeat timeout.
- Match one-shot watch notifications by registration mode and whether the watched
  node existed. Removal notifications remain specific to the watch category.
- Restrict the basic sample's plaintext credential override to loopback endpoints.

### Changed

- Reuse the heartbeat timer and dispatch watch events without intermediate target
  lists to reduce per-activity allocations.

## [1.0.1] - 2026-11-07

### Added

- Publish `ZkLink`, `ZkLink.Extensions.DependencyInjection` and `ZkLink.Analyzers`
  together at the same version, with installed-package checks for all three.
- Include repository metadata, license and third-party notices in the analyzer
  package. Core and DI include adjacent portable symbol packages.

### Fixed

- Serialize fault-proxy tests that scan host processes and align their signal
  observation guard with the existing bounded attribution lookup.
- Use the simpler verified-package and NuGet trusted-publishing release flow.
  Sustained soak and controlled benchmarks remain separate production
  qualification and are not claimed by this release.

## [1.0.0] - 2026-11-07

This release preserves the existing 0.1.0 shipped API baseline; new array
overloads are recorded separately and the dependency-injection API is revised.
Sustained resource and performance qualification remains in progress; see
[release readiness](docs/reference/release-readiness.md) for the open evidence.

### Added

- Null-preserving `byte[]?` overloads for node create/update, transaction create/update
  descriptors and `ZNodeData` construction, alongside the existing memory overloads.
- A constructor-injectable `IZooKeeperClientAccessor` for host-owned sessions. This
  replaces direct client registration in the unpublished DI integration and avoids
  per-resolution disposal tracking and child-scope disposal failures.
- NuGet package metadata and portable symbols for the DI project. Publication and
  DI-specific Native AOT qualification remain separate checks.
- A leader election tutorial and runnable sample using three separate sessions,
  ephemeral sequential candidates and predecessor watches, verified in the
  operations matrix on both pinned server versions.

- Soak socket ownership checks now retain original handles and exact connection
  endpoints, excluding unrelated namespace listeners that share a port number.
  Bounded failure snapshots and regression controls preserve detection of
  retained listeners and TCP peers under the existing deadlines.

- `just zk-soak-isolated [seconds] [seed]` runs the soak in a pinned Linux
  runtime with private proxy listeners, source/binary integrity checks, bounded
  supervision and retained resource/cleanup evidence. CI checks short workloads,
  driver termination and supervisor interruption on both server versions.

- Observer-endpoint verification on both pinned server versions, including
  writes, same-session watch recovery and authenticated cleanup.
- Native sent-cancellation verification with an independently observed committed
  write, `Unknown` outcome and no replay; dedicated native online-revocation
  controls are included in candidate verification.
- One shared candidate bundle for managed/native verification, with immutable
  package/symbol checksums, provenance and required production-evidence checks
  before publication. Public-feed installation and indexed symbols are checked
  after publishing.

- Docker-free core package inspection and installed-consumer identity checks,
  with separate Linux, Windows and macOS CI jobs. `just package-inspect` runs
  these checks locally; the Linux live consumer matrix remains separate.
- Windows/macOS native live CI uses disposable three-voter Java ensembles for
  both pinned ZooKeeper versions, with Gradle-verified dependencies, portable
  certificate generation, authenticated readiness and owned process cleanup.
  `just aot-portable-check` runs the same native checks without Docker or the
  OpenSSL CLI; remote platform qualification remains separately recorded.
- Recorded successful native publication and direct execution on all four
  targets, plus 48 secure live cases across both pinned server versions.

### Fixed

- Bound certificate status downloads by the connection-attempt budget where the
  platform supports per-request limits, and recheck cancellation before exposing
  an authenticated transport. macOS native certificate cleanup can outlive the
  caller's cancellation or deadline; see
  [secure connections](docs/how-to/verify-secure-connections.md) for the platform limits.

- Native publication uses the tracked NuGet configuration filename casing on
  case-sensitive filesystems.
- Windows security fixtures import client certificates with temporary platform
  key storage required by Schannel, releasing owned certificates on disposal.

## [0.1.0] - 2026-10-28

### Fixed

- Requests remain owned by the scheduler when xid allocation fails, so teardown
  completes their tasks and releases their byte reservations.
- Automatic watch cleanup retains retry intent after a local preparation failure
  on a live connection and observes every background task exception.
- Watch documentation consistently states that canceling event enumeration
  disposes the registration locally and schedules best-effort server cleanup.
- Watch restoration now retries timeout/session-moved responses within the owned
  session budget and treats expiry/authentication responses as terminal failures.
- Established-session readiness waits and watch streams report terminal session
  failures consistently during reconnect.
- Restoration completion, readiness and gap publication share the session lock,
  preserving cleanup when disposal races the final acknowledgment.
- Close now rejects unsent watch maintenance instead of allowing it onto the wire
  after `closeSession`.
- Meter construction now uses the same listener-failure isolation as instrument
  registration.
- Protocol writer size calculations can no longer surface checked-integer
  overflow instead of the documented malformed-record failure.
- Local watch cleanup now checks capacity explicitly before recreating bucket
  metadata.

### Changed

- Updated the pinned .NET SDK to 10.0.403, retaining exact-version selection.
- Removed telemetry gauge observation from scheduler paths that cannot change
  request, byte, or tombstone pressure.
- Added debug-only assertions for caller-held session-gate contracts in request,
  watch, and shared event-budget bookkeeping.
- Extracted per-attempt handshake, authentication, and watch-restoration
  sequencing from the session orchestrator without changing session ownership.
- Narrowed the watch manager's session dependency to an explicit internal
  handoff with direct substitute-based coverage.
- Clarified and directly tested terminal state-stream completion after buffered
  snapshots, matching existing watch-stream behavior.

### Added

- A core NuGet release workflow with tag/version/changelog validation, reusable
  build/live/native verification gates, installed-consumer checks of the exact
  release package, provenance attestations and NuGet trusted publishing.

- Native AOT analysis and packed-package smoke consumers, host-specific publish
  commands, executable identity checks and isolated TLS/mTLS live runners.
  Separate CI jobs define four-RID publication and Linux live execution.

- `just package-check` builds and inspects a local core candidate and portable
  symbols, checks embedded sources and dependencies, then compiles and runs
  installed-package examples on every node of both pinned server versions.
  A separate CI job retains the candidate and verification evidence.

- `just bench-recovery [watches]` measures controlled same-session recovery of
  10,000 distinct persistent-watch paths on both pinned versions, with native
  restore-frame/path counts, held-ack readiness checks, complete gap delivery,
  all-path post-recovery validation, resource reports and a smaller CI selection.

- `just bench-watches [seconds]` measures persistent-watch fan-out to 1, 32 and
  256 logical consumers on both pinned versions, with exact delivery/progress
  checks, bounded queues, latency/resource reports, shared live-fixture tooling
  and a separate CI smoke selection.

- `just bench-live [seconds]` measures get/set workloads at 1, 32 and 256
  concurrent requests on both pinned server versions, with latency histograms,
  process allocation/GC/memory observations, isolated case processes and a
  bounded CI smoke selection with verified fixture cleanup.

- A server-free BenchmarkDotNet suite for protocol encoding/decoding and framing,
  with raw results, environment metadata, reviewed allocation budgets and a
  separate allocation CI job. Run `just bench` or `just bench-allocations`.

- `just zk-soak [seconds] [seed]` runs a bounded seeded workload on both pinned
  versions, combining concurrent CRUD, client churn, cancellation and same-session
  watch recovery with streaming resource evidence, growth thresholds and a
  separate short CI selection. Durations support two-minute defaults and longer
  explicit runs with retained seed and outcome counts.

- `just zk-watch-pressure-faults` verifies slow watch consumers, actual heartbeat
  progress, shared state/watch event limits, explicit overflow with buffered FIFO
  delivery, unread-handle disposal and repeated capacity/counter cleanup on both
  pinned versions, with a separate CI selection and failed-run cleanup checks.

- Leader peer-isolation cases extend `just zk-peer-partition-faults` to separate
  leader and follower cases on both pinned versions, verifying replacement
  election, majority progress, session/watch recovery, no replay and old-leader
  return as a follower, with role-specific artifacts and guarded healing.

- `just zk-peer-partition-faults` isolates an observed follower's peer interface
  on both pinned versions, preserving process/client identities and verifying
  majority progress, minority write failure, same-session/watch recovery,
  no replay and replica consistency after healing, with a separate CI selection.
- Outgoing request/heartbeat loss cases extend `just zk-partition-faults` to both
  directions independently, checking incoming watch delivery, accurate unknown
  outcomes and no forwarding or replay of discarded writes after healing.

- `just zk-partition-faults` checks one-way incoming traffic loss, forwarded
  heartbeats, session/watch recovery or terminal local loss and healed-proxy
  cleanup on both pinned server versions.

- `just zk-quorum-faults` checks brief recovery and terminal local loss after
  stopping two voters, with no uncertain-create replay and verified cleanup on
  both pinned server versions.

- `just zk-leader-faults` verifies replacement election, preserved sessions and
  watches, no uncertain-create replay and old-leader return as a follower on both
  pinned server versions, using shared follower/leader fault infrastructure.

- Dedicated follower-outage tests, labeled disposable ensembles and
  `just zk-follower-faults` with a separate CI job on both pinned server versions.
- Verification of retained sessions/ephemerals, watch restoration before readiness,
  uncertain sequential creates without replay, and bounded rollback after a stop.

- BCL tracing and metrics for connections, operations, recovery, heartbeat and
  watch pressure, with bounded diagnostic delivery and sensitive-data exclusion.
- Controlled listener tests and live telemetry verification on both pinned
  ZooKeeper versions, including secure connection rejection.

- Disposable client TLS/mTLS ensembles, generated certificates, certificate
  rejection and secure node/transaction/watch recovery tests on both pinned patches.
- Distinct digest and X.509 ACL checks, trusted connections on every secure node,
  and explicit plaintext/expired-certificate negative controls.
- `just zk-security-matrix`, a dedicated CI job, private fixture cleanup and
  scanning of retained evidence for private material.
- `just zk-security-concurrency` runs synchronized TLS rejection rounds with
  valid control requests and safe timing diagnostics on both pinned patches.

- Optional `ZkLink.Analyzers` Roslyn package with six security, watch-ownership
  and async-usage diagnostics, compilation tests and packed-consumer verification.

- Optional `ZkLink.Extensions.DependencyInjection` registration with one shared
  host-connected client, asynchronous startup, acknowledged shutdown and lifecycle tests.

- Controlled tests for interrupted multi-batch restoration, stale generations,
  consumed one-shots and terminal session outcomes, plus live dropped-reset-reply
  and local-loss checks on both pinned server versions.

- Persistent and recursive `AddWatchAsync` subscriptions with repeated buffered
  delivery, profile-aware shared removal and bounded extended restoration.
- Explicit `ReconnectedWithGap` events with connection generations, controlled
  cancellation/overflow checks and live reconnect tests on both pinned patches.
- Safe common-profile watch ownership for 3.8 servers, with independent modes
  at one path enabled by the existing 3.9 compatibility profile.
- Correct successful add-watch decoding and a Java-generated acknowledgment fixture.

- One-shot existence/data/children watched reads with owned handles, immutable
  events, single-consumer streams and reader-ordered registration.
- Shared/local/server-confirmed removal, canceled-request cleanup, a shared
  state/watch event budget and same-session restoration before readiness.
- Controlled-peer watch races and 10,000-path restoration checks, live watch tests
  on both pinned patches, and a runnable `--watches` example.

- Explicit `EnableTtlNodes` opt-in for TTL creation in `CreateAsync` and
  `MultiAsync`, retaining integer-millisecond bounds and no automatic replay.
- TTL-enabled/disabled fixtures, a separate live CI job and `just zk-ttl-matrix`
  for both pinned versions, including eventual cleanup and container disappearance.

- Public `GetEphemeralsAsync`, `GetAllChildrenNumberAsync` and `WhoAmIAsync`, with
  immutable results, textual-prefix/chroot semantics and existing request outcomes.
- Controlled-peer and two-version live auxiliary tests, plus a runnable
  `--auxiliary` sample that prints no identity values.

- Root MIT `LICENSE` and central package author, copyright and license metadata.

- Typed `MultiAsync` atomic writes and `MultiReadAsync` read batches, with closed
  operation/result types, ordered owned results and whole-batch input capture.
- Complete rejected-transaction diagnostics with the actual request ID, failing
  member index and raw member codes; unknown outcomes are never replayed.
- Controlled-peer cancellation/validation checks and live transaction success,
  rollback, chroot, read-error and real dropped-response tests on both patches.
- A runnable `--transactions` example and transaction guides; the live matrix
  exercises it on every node.

- Public node operations: exists, data, children, create, set-data and delete,
  plus ACL reads/replacement with separate data and ACL version conditions.
- Persistent, ephemeral, sequential and container creation, with explicit ACLs,
  returned path/stat and chroot translation; TTL creation requires explicit opt-in.
- Live xUnit node/ACL tests on ZooKeeper 3.8.7 and 3.9.6, including null/empty and
  large data, conflicts, authorization and ephemeral removal after close.
- `just zk-operations-matrix`, a separate live CI job with retained logs, and a
  runnable CRUD example through the basic sample's `--nodes` option.

- Connectable client with validated options, TCP/TLS, optional custom trust roots
  and client certificates, digest authentication and same-session reconnect.
- Immutable session snapshots and atomic state subscriptions with bounded buffering.
- Request scheduling with count/byte limits, ordered replies, cancellation and
  timeout outcomes, late-reply bookkeeping and no automatic application replay.
- Negotiated-timeout heartbeats, endpoint updates and acknowledged asynchronous
  close with cleanup on cancellation or failure.
- Public `SyncAsync`, a runnable connection sample and managed connection smoke
  checks against every node of ZooKeeper 3.8.7 and 3.9.6.
- Virtual-time lifecycle tests and loopback TLS/mTLS certificate checks. Live
  secure-server and broader recovery qualification remain open.

- Initial .NET 10 solution (`src/ZkLink`) with C# 14, nullable reference types,
  warnings as errors, deterministic builds, central package management, locked
  dependencies and a pinned SDK.
- Internal ZooKeeper Jute primitives: checked big-endian integers, booleans,
  strings, buffers and vectors, with explicit protocol limits.
- Internal `Stat` and request/reply header wire records.
- Internal request/response bodies for node, ACL, transaction and control
  messages, with strict handshake, result-shape and transaction-terminator checks.
- Connection-string parsing, upstream-compatible path validation and bounded
  chroot translation for requests, results, notifications and restoration paths.
- Bounded asynchronous ZooKeeper frame reader and writer with validated frame
  and buffer limits.
- Initial public contract types and an unshipped public API baseline: endpoints,
  create options and modes, ACLs and permissions, node data/stat/children and
  version records, request outcomes and operation records, client identity,
  watch removal results, and the ZooKeeper exception hierarchy with multi
  diagnostics.
- Protocol tests using xUnit v3, NSubstitute stream fault injection and Apache
  Java/Jute golden bytes for primitive and record encoding, plus framing and
  malformed-input coverage.
- Contract tests for the initial public types.
- Gradle-managed Apache Java fixtures for every implemented opcode and all
  UTF-16 path code units, with request verification in both languages.
- Bounded scripted peers and loopback fake-server tests for fragmented,
  delayed, partial and dropped messages, plus an initial codec allocation check.
- Apache ZooKeeper 3.8.7 and 3.9.6 local Compose fixtures pinned by image
  digest, with `just` lifecycle commands and a two-version smoke matrix that
  verifies the exact server version and authenticated readiness.
- Project documentation: README, driver specification, implementation plan and
  acceptance scenarios, research baseline, foundation ADR and third-party
  notices.
