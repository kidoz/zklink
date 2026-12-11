using NSubstitute;
using ZkLink.Configuration;
using ZkLink.Diagnostics;
using ZkLink.Protocol;
using ZkLink.Requests;
using ZkLink.Sessions;
using ZkLink.Watches;

namespace ZkLink.Protocol.Tests.Sessions;

public sealed class WatchManagerTests
{
    [Fact]
    [Trait("Acceptance", "T26")]
    public void ReconnectGapUsesTheNarrowSessionHandoff()
    {
        var gate = new object();
        using var options = ClientOptionsSnapshot.Capture(SessionFixture.Options(events: 8));
        var telemetry = new TelemetryState();
        var session = Substitute.For<IWatchSession>();
        session.Telemetry.Returns(telemetry);
        session.Session.Returns(
            new ZooKeeperSessionSnapshot(
                ZooKeeperSessionState.Connected,
                1,
                TimeSpan.FromSeconds(10),
                TimeSpan.FromSeconds(10),
                17,
                0,
                ZooKeeperCloseStatus.None,
                null
            )
        );
        var manager = new WatchManager(gate, options, new EventBudget(gate, 8, telemetry), session);
        var info = new ZooKeeperRequestInfo(ZooKeeperOperation.AddWatch, path: "/node");
        var intent = manager.Begin("/node", ZooKeeperWatchMode.Persistent, info);
        var pending = SessionTestSupport.CreatePendingRequest(info, options, gate);
        var reply = new WireReply(new ReplyHeader(1, 1, 0), new EmptyResult());
        lock (gate)
        {
            intent.Replied(pending, reply);
            Assert.True(manager.Reconnected());
        }

        Assert.True(manager.TryRead(intent.Watch, out var value));
        Assert.NotNull(value);
        Assert.Equal(ZooKeeperWatchEventKind.ReconnectedWithGap, value.Kind);
        Assert.Equal(17, value.ConnectionGeneration);
        lock (gate)
        {
            manager.Finish(null);
        }
    }

    [Fact(Timeout = 10000)]
    [Trait("Acceptance", "T29")]
    public async Task OverlappingServerRemovalLeavesTheNewHandleUsableAndRetryable()
    {
        using var fixture = new RemovalFixture();
        var removal = new TaskCompletionSource<WireReply>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        IRequestObserver? observer = null;
        fixture
            .Session.SubmitWatchRemoval(
                Arg.Any<WatchRequest>(),
                Arg.Any<IRequestObserver>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(call =>
            {
                observer = call.Arg<IRequestObserver>();
                return removal.Task;
            });
        var first = fixture.Register();
        var removing = first.RemoveAsync(
            WatchRemovalMode.ServerConfirmed,
            TestContext.Current.CancellationToken
        );
        var second = fixture.Register();

        await Assert
            .ThrowsAsync<ZooKeeperBackpressureException>(() =>
                second.RemoveAsync(
                    WatchRemovalMode.ServerConfirmed,
                    TestContext.Current.CancellationToken
                )
            )
            .ConfigureAwait(true);
        Assert.True(second.Active);
        Assert.False(second.Suppressed);
        Assert.Equal(1, fixture.Manager.Count);
        lock (fixture.Gate)
        {
            Assert.True(
                fixture.Manager.Dispatch(
                    new WireNotification(
                        (int)ZooKeeperWatchEventKind.NodeDataChanged,
                        3,
                        "/node",
                        2
                    )
                )
            );
        }
        Assert.True(fixture.Manager.TryRead(second, out var value));
        Assert.Equal(ZooKeeperWatchEventKind.NodeDataChanged, value!.Kind);
        lock (fixture.Gate)
        {
            observer!.Replied(fixture.Pending, fixture.Reply);
            removal.SetResult(fixture.Reply);
        }
        await removing.ConfigureAwait(true);
        removal = new TaskCompletionSource<WireReply>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var retry = second.RemoveAsync(
            WatchRemovalMode.ServerConfirmed,
            TestContext.Current.CancellationToken
        );
        Assert.False(retry.IsCompleted);
        lock (fixture.Gate)
        {
            observer!.Replied(fixture.Pending, fixture.Reply);
            removal.SetResult(fixture.Reply);
        }
        await retry.ConfigureAwait(true);
        Assert.Equal(0, fixture.Manager.Count);
    }

    [Theory(Timeout = 10000)]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Acceptance", "T29")]
    public async Task ConfirmAfterLocalDisposalPreservesAReplacementOfAnotherMode(bool acknowledged)
    {
        using var fixture = new RemovalFixture();
        var old = fixture.Register();
        await old.DisposeAsync();
        lock (fixture.Gate)
        {
            fixture.Manager.Detached();
        }
        var replacement = fixture.Manager.Begin(
            "/node",
            ZooKeeperWatchMode.OneShotData,
            fixture.Info
        );
        if (acknowledged)
        {
            lock (fixture.Gate)
            {
                replacement.Replied(fixture.Pending, fixture.Reply);
            }
        }
        var result = await old.RemoveAsync(
            WatchRemovalMode.ServerConfirmed,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(WatchRemovalStatus.SharedRegistrationRetained, result.Status);
        _ = fixture
            .Session.DidNotReceiveWithAnyArgs()
            .SubmitWatchRemoval(default!, default!, TestContext.Current.CancellationToken);
        Assert.False(replacement.Watch.Suppressed);
    }

    [Theory(Timeout = 10000)]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Acceptance", "T29")]
    public async Task InlineCleanupCancellationDoesNotLatchAnAbsentRequest(bool timeout)
    {
        using var fixture = new RemovalFixture();
        var attempts = 0;
        var outstanding = new TaskCompletionSource<WireReply>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        fixture
            .Session.TryWatchCleanup(
                Arg.Any<WatchRequest>(),
                Arg.Any<IRequestObserver>(),
                out Arg.Any<Task<WireReply>?>()
            )
            .Returns(call =>
            {
                attempts++;
                if (attempts == 1)
                {
                    call.Arg<IRequestObserver>().Canceled(fixture.Pending);
                    Exception error = timeout
                        ? new ZooKeeperTimeoutException(fixture.Info, RequestOutcome.NotSent)
                        : new ZooKeeperOperationCanceledException(
                            fixture.Info,
                            RequestOutcome.NotSent,
                            new CancellationToken(true)
                        );
                    call[2] = Task.FromException<WireReply>(error);
                }
                else
                {
                    call[2] = outstanding.Task;
                }
                return true;
            });
        await fixture.Register().DisposeAsync().ConfigureAwait(true);
        TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
        lock (fixture.Gate)
        {
            fixture.Manager.PrepareCleanup();
            Assert.Equal(1, attempts);
            fixture.Manager.PrepareCleanup();
            Assert.Equal(2, attempts);
            fixture.Manager.PrepareCleanup();
            Assert.Equal(2, attempts);
        }
        outstanding.SetResult(fixture.Reply);
    }

    [Theory(Timeout = 10000)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [Trait("Acceptance", "T29")]
    public async Task AbandonedCleanupRetriesOnlyWhileConnected(bool inline, bool disconnected)
    {
        TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
        using var fixture = new RemovalFixture();
        var attempts = 0;
        IRequestObserver? observer = null;
        var outstanding = new TaskCompletionSource<WireReply>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        fixture
            .Session.TryWatchCleanup(
                Arg.Any<WatchRequest>(),
                Arg.Any<IRequestObserver>(),
                out Arg.Any<Task<WireReply>?>()
            )
            .Returns(call =>
            {
                attempts++;
                observer = call.Arg<IRequestObserver>();
                if (inline && attempts == 1)
                {
                    observer.Abandoned(fixture.Pending);
                    call[2] = Task.FromException<WireReply>(new InvalidDataException());
                }
                else
                {
                    call[2] = outstanding.Task;
                }
                return true;
            });
        await fixture.Register().DisposeAsync();
        lock (fixture.Gate)
        {
            if (disconnected)
            {
                fixture.Session.Session.Returns(
                    new ZooKeeperSessionSnapshot(
                        ZooKeeperSessionState.Disconnected,
                        1,
                        TimeSpan.FromSeconds(10),
                        TimeSpan.FromSeconds(10),
                        1,
                        0,
                        ZooKeeperCloseStatus.None,
                        null
                    )
                );
            }
            fixture.Manager.PrepareCleanup();
            Assert.Equal(1, attempts);
            if (!inline)
            {
                observer!.Abandoned(fixture.Pending);
                outstanding.SetException(new InvalidDataException());
                outstanding = new TaskCompletionSource<WireReply>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
            }
            fixture.Manager.PrepareCleanup();
            Assert.Equal(disconnected ? 1 : 2, attempts);
            fixture.Manager.PrepareCleanup();
            Assert.Equal(disconnected ? 1 : 2, attempts);
            if (!disconnected)
            {
                observer!.Replied(fixture.Pending, fixture.Reply);
                outstanding.SetResult(fixture.Reply);
            }
        }
    }

    [Fact(Timeout = 10000)]
    [Trait("Acceptance", "T29")]
    public async Task CancelingEnumerationAtWatchCapacitySuppressesOnlyItsOwnHandle()
    {
        using var fixture = new RemovalFixture();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var other = fixture.Register("/other");
        var watch = fixture.Register();
        Assert.Equal(2, fixture.Manager.Count);
        await using var events = watch
            .ReadEventsAsync(stop.Token)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);
        var reading = events.MoveNextAsync().AsTask();
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        Assert.True(watch.Suppressed);
        Assert.False(watch.Active);
        Assert.Equal(1, fixture.Manager.Count);
        Assert.True(other.Active);
        fixture.Session.Received().WakeWriter();
        lock (fixture.Gate)
        {
            fixture.Manager.PrepareCleanup();
        }
        fixture
            .Session.Received(1)
            .TryWatchCleanup(
                Arg.Is<WatchRequest>(request => request.Path == watch.Path),
                Arg.Any<IRequestObserver>(),
                out Arg.Any<Task<WireReply>?>()
            );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Acceptance", "T29")]
    public void PendingSharerOwnsCleanupUntilCancellationOrFinalDisposal(bool cancelBeforeSend)
    {
        using var fixture = new RemovalFixture();
        var first = fixture.Register();
        var next = fixture.Manager.Begin(first.Path, first.Mode, fixture.Info);
        fixture.Manager.Dispose(first);
        lock (fixture.Gate)
        {
            fixture.Manager.PrepareCleanup();
            if (cancelBeforeSend)
            {
                next.Canceled(fixture.Pending);
            }
            else
            {
                next.Replied(fixture.Pending, fixture.Reply);
                fixture.Manager.PrepareCleanup();
                Assert.True(next.Watch.Active);
                fixture.Manager.Dispose(next.Watch);
            }
            fixture.Session.DidNotReceiveWithAnyArgs().TryWatchCleanup(default!, default!, out _);
            fixture.Manager.PrepareCleanup();
            fixture
                .Session.Received(1)
                .TryWatchCleanup(
                    Arg.Is<WatchRequest>(request =>
                        request.Path == first.Path && request.Mode == WatchProtocol.Any
                    ),
                    Arg.Any<IRequestObserver>(),
                    out Arg.Any<Task<WireReply>?>()
                );
            Assert.Equal(0, fixture.Manager.Count);
        }
    }

    [Fact(Timeout = 10000)]
    [Trait("Acceptance", "T29")]
    [Trait("Acceptance", "T35")]
    public void CleanupDrainsDistinctPathsOnceWithoutCopyingTheBacklog()
    {
        const int paths = 4096;
        var token = TestContext.Current.CancellationToken;
        using var fixture = new RemovalFixture(paths);
        var removed = new HashSet<string>(paths, StringComparer.Ordinal);
        var completed = Task.FromResult(fixture.Reply);
        fixture
            .Session.TryWatchCleanup(
                Arg.Any<WatchRequest>(),
                Arg.Any<IRequestObserver>(),
                out Arg.Any<Task<WireReply>?>()
            )
            .Returns(call =>
            {
                Assert.True(removed.Add(call.Arg<WatchRequest>().Path));
                call.Arg<IRequestObserver>().Replied(fixture.Pending, fixture.Reply);
                call[2] = completed;
                return true;
            });
        for (int i = 0; i < paths; i++)
        {
            token.ThrowIfCancellationRequested();
            var watch = fixture.Register($"/node-{i}");
            fixture.Manager.Dispose(watch);
        }
        lock (fixture.Gate)
        {
            fixture.Manager.PrepareCleanup();
            Assert.Single(removed);
            // Even the keys alone would cost over 60 KiB per snapshot on a 64-bit runtime.
            // Allow ample room for the request, observer and substitute call tracking.
            const int sample = 64;
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < sample; i++)
            {
                fixture.Manager.PrepareCleanup();
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(
                allocated < sample * 24 * 1024,
                $"Allocated {allocated} bytes for {sample} removals."
            );
            Assert.Equal(sample + 1, removed.Count);
            for (int i = sample + 1; i < paths; i++)
            {
                fixture.Manager.PrepareCleanup();
            }
            Assert.Equal(paths, removed.Count);
        }
    }

    private sealed class RemovalFixture : IDisposable
    {
        internal object Gate { get; } = new();
        private readonly ClientOptionsSnapshot _options;
        internal IWatchSession Session { get; } = Substitute.For<IWatchSession>();
        internal WatchManager Manager { get; }
        internal ZooKeeperRequestInfo Info { get; } =
            new(ZooKeeperOperation.RemoveWatches, path: "/node");
        internal PendingRequest Pending { get; }
        internal WireReply Reply { get; } = new(new ReplyHeader(1, 1, 0), new EmptyResult());

        internal RemovalFixture(int watches = 2)
        {
            _options = ClientOptionsSnapshot.Capture(SessionFixture.Options(watches: watches));
            var telemetry = new TelemetryState();
            Session.Telemetry.Returns(telemetry);
            Session.Session.Returns(
                new ZooKeeperSessionSnapshot(
                    ZooKeeperSessionState.Connected,
                    1,
                    TimeSpan.FromSeconds(10),
                    TimeSpan.FromSeconds(10),
                    1,
                    0,
                    ZooKeeperCloseStatus.None,
                    null
                )
            );
            Manager = new WatchManager(
                Gate,
                _options,
                new EventBudget(Gate, 8, telemetry),
                Session
            );
            Pending = SessionTestSupport.CreatePendingRequest(Info, _options, Gate);
        }

        internal ZooKeeperWatch Register(string path = "/node")
        {
            var intent = Manager.Begin(
                path,
                ZooKeeperWatchMode.Persistent,
                new ZooKeeperRequestInfo(ZooKeeperOperation.AddWatch, path: path)
            );
            lock (Gate)
            {
                intent.Replied(Pending, Reply);
            }
            return intent.Watch;
        }

        public void Dispose()
        {
            lock (Gate)
            {
                Manager.Finish(null);
            }
            _options.Dispose();
        }
    }
}
