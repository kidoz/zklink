set positional-arguments

# List available shortcuts.
default:
    @just --list

# Restore the pinned local .NET tools.
tools:
    dotnet tool restore

# Restore tools and solution dependencies.
restore: tools
    dotnet restore ZkLink.slnx

# Build the solution (Release by default).
build configuration="Release":
    dotnet build ZkLink.slnx --configuration "$1"

# Run a selected test project on one target framework (net10.0 or net11.0) through Microsoft.Testing.Platform.
test project framework="net10.0":
    dotnet test --project "$1" --configuration Release --framework "$2"

# Pack and inspect the core, then run installed-package examples on both versions.
package-check:
    bash dev/test-core-package.sh

# Inspect the packed core and installed consumer without starting servers.
package-inspect:
    python3 dev/prepare-core-package.py

# Publish native analysis and packed consumers on the current target host.
aot-publish:
    python3 dev/prepare-aot.py

# Publish and directly exercise native consumers on both secure server versions.
aot-check:
    bash dev/test-native-aot.sh

# Run the native secure matrix without Docker or the OpenSSL CLI.
aot-portable-check:
    PYTHONDONTWRITEBYTECODE=1 python3 dev/test-portable-aot.py

# Run protocol/framing benchmarks and retain raw results (Short job by default).
bench *args:
    bash dev/run-benchmarks.sh "$@"

# Measure live get/set requests on both pinned versions (seconds per case).
bench-live seconds="5":
    bash dev/run-live-benchmarks.sh "$1"

# Measure shared persistent-watch fan-out on both pinned versions (seconds per case).
bench-watches seconds="5":
    bash dev/run-live-benchmarks.sh --watches "$1"

# Recover persistent watches on distinct paths (10000 by default, 100 for smoke).
bench-recovery watches="10000":
    bash dev/run-live-benchmarks.sh --recovery "$1"

# Check the measured allocation budgets without a timing gate.
bench-allocations output="artifacts/benchmarks/allocations.json":
    dotnet run --project benchmarks/ZkLink.Benchmarks -c Release -- --allocations "$1"

# Format C# and project XML with the pinned CSharpier tool.
format: tools
    dotnet csharpier format .

# Fail if C# or project XML needs formatting.
format-check: tools
    dotnet csharpier check .

# Check formatting and build the solution.
check: format-check build

# Validate the Compose configuration.
zk-check version="3.9.6":
    docker compose --env-file "dev/zookeeper-$1.env" config --quiet

# Start ZooKeeper and wait for authenticated readiness on all three nodes.
zk-up version="3.9.6":
    docker compose --env-file "dev/zookeeper-$1.env" up -d --wait --wait-timeout 90

# Show ZooKeeper container health and host ports.
zk-status version="3.9.6":
    docker compose --env-file "dev/zookeeper-$1.env" ps

# Print ZooKeeper logs; redirect to a file before cleanup when needed.
zk-logs version="3.9.6":
    docker compose --env-file "dev/zookeeper-$1.env" logs --no-color

# Remove the local test ensemble and its disposable data volumes.
zk-down version="3.9.6":
    docker compose --env-file "dev/zookeeper-$1.env" down --volumes

# Smoke-test both pinned ZooKeeper versions with isolated projects, logs, and cleanup.
zk-matrix:
    bash dev/test-zookeeper-matrix.sh

# Connect with the managed driver, authenticate, sync and close on every pinned server node.
zk-driver-matrix:
    bash dev/test-zookeeper-matrix.sh --driver

# Verify node, ACL, transaction, auxiliary, watch and election examples on both versions.
zk-operations-matrix:
    bash dev/test-zookeeper-matrix.sh --operations

# Verify required digest authentication and explicit unsupported-SASL failure on both versions.
zk-authentication:
    bash dev/test-zookeeper-matrix.sh --authentication

# Verify explicit TTL creation with enabled and disabled servers on both pinned versions.
zk-ttl-matrix:
    bash dev/test-zookeeper-matrix.sh --ttl

# Verify client TLS, mTLS, certificate rejection and secure recovery on both pinned versions.
zk-security-matrix:
    bash dev/test-zookeeper-security.sh

zk-security-concurrency:
    bash dev/test-zookeeper-security.sh --concurrent

# Stop one observed follower and verify same-session recovery on both pinned versions.
zk-follower-faults:
    bash dev/test-zookeeper-node-faults.sh follower

# Stop the observed leader and verify election plus session/watch recovery on both versions.
zk-leader-faults:
    bash dev/test-zookeeper-node-faults.sh leader

# Lose quorum and verify retained sessions or local loss on both pinned versions.
zk-quorum-faults:
    bash dev/test-zookeeper-node-faults.sh quorum

# Discard each direction of client traffic independently and verify recovery or local loss.
zk-partition-faults:
    bash dev/test-zookeeper-node-faults.sh partition

# Isolate each leader/follower peer interface and verify election and recovery.
zk-peer-partition-faults:
    bash dev/test-zookeeper-node-faults.sh peer

# Verify slow watch consumers, shared event limits and overflow on both versions.
zk-watch-pressure-faults:
    bash dev/test-zookeeper-node-faults.sh pressure

# Verify server-confirmed expiry, terminal watches and no session replacement or replay.
zk-session-expiry:
    bash dev/test-zookeeper-node-faults.sh expiry

# Run a seeded bounded workload on both versions (30..86400 seconds per version).
zk-soak seconds="120" seed="1729":
    bash dev/test-zookeeper-soak.sh "$1" "$2"

# Run the same workload in an owned Linux namespace with continuous supervision.
zk-soak-isolated seconds="120" seed="1729":
    python3 dev/supervise-zookeeper-soak.py --seconds "$1" --seed "$2"
