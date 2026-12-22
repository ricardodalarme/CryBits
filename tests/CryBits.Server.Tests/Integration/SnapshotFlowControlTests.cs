using System.Buffers;
using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using CryBits.Server.Interest;
using CryBits.Server.Replication;
using CryBits.Server.Tests.Replication;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers the snapshot flow control the composed tick applies: the slow-client hint reaches the interest
/// policy, a deferred spawn is retried, and the local player is never starved.
/// </summary>
public sealed class SnapshotFlowControlTests
{
    private static readonly SnapshotBandwidthPolicy TinyBudget = new(1, 1);
    private static readonly SnapshotBandwidthPolicy DefaultBudget = new(24 * 1024, 8 * 1024);

    [Fact]
    public async Task A_slow_client_hint_lowers_the_interest_radius()
    {
        using var harness = new RuntimeHarness(
            radiusChunks: 2,
            flowPolicy: new SnapshotClientFlowPolicy
            {
                SlowClientBacklogSnapshots = 1,
                SlowClientIntervalTicks = 2,
            });

        _ = harness.SpawnPlayer();
        JoinedSession session = await harness.JoinAsync();

        // The first snapshot is unacknowledged, so the next build sees one snapshot of backlog.
        harness.Tick();
        harness.Tick();

        Assert.True(harness.Interest.TryGetObserver(session.Id, out ObserverInterest observer));
        Assert.True(observer.IsSlowClient);
        Assert.Equal(1, observer.Policy.RadiusChunks);
    }

    [Fact]
    public async Task A_deferred_spawn_is_retried_until_it_fits()
    {
        using var harness = new RuntimeHarness(radiusChunks: 2, budget: TinyBudget);
        _ = harness.SpawnPlayer();
        EntityHandle npc = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        EntityKey npcKey = harness.Zone.World.Entities.Key(npc);
        JoinedSession session = await harness.JoinAsync();

        harness.Tick();

        SnapshotReadResult first = DecodeLast(session);
        Assert.DoesNotContain(first.Spawns, spawn => spawn.Key == npcKey);
        Assert.True(harness.Interest.TryGetObserver(session.Id, out ObserverInterest observer));
        Assert.Contains(observer.PendingSpawns.ToArray(), handle => handle == npc);

        // A budget that fits both entities: the spawn that was deferred is retried, not lost.
        harness.Interest.SetPolicy(
            session.Id,
            new InterestPolicy(2, budget: DefaultBudget));

        harness.Tick();

        SnapshotReadResult second = DecodeLast(session);
        Assert.Contains(second.Spawns, spawn => spawn.Key == npcKey);
    }

    [Fact]
    public async Task The_local_player_is_never_deferred()
    {
        using var harness = new RuntimeHarness(radiusChunks: 2, budget: TinyBudget);
        _ = harness.SpawnPlayer();
        _ = ReplicationTestKit.NewNpc(harness.Zone, 12, 10);
        JoinedSession session = await harness.JoinAsync();

        harness.Tick();

        Assert.True(harness.Interest.TryGetObserver(session.Id, out ObserverInterest observer));
        SnapshotReadResult decoded = DecodeLast(session);

        Assert.Contains(decoded.Spawns, spawn => spawn.Id == observer.LocalPlayer);
        Assert.Equal(1, harness.Metrics.SnapshotsDeferredCount);
    }

    [Fact]
    public async Task A_slow_client_recovers_its_radius_after_clean_builds()
    {
        using var harness = new RuntimeHarness(
            radiusChunks: 2,
            flowPolicy: new SnapshotClientFlowPolicy
            {
                SlowClientBacklogSnapshots = 1,
                SlowClientIntervalTicks = 1,
                MinimumRadiusChunks = 1,
                SlowClientRecoveryBuilds = 3,
            });

        _ = harness.SpawnPlayer();
        JoinedSession session = await harness.JoinAsync();

        harness.Tick();
        harness.Tick();

        Assert.True(harness.Interest.TryGetObserver(session.Id, out ObserverInterest observer));
        Assert.True(observer.IsSlowClient);
        Assert.Equal(1, observer.Policy.RadiusChunks);

        // The client catches up: every snapshot is acknowledged before the next build, so the measured
        // backlog stays below the threshold and the recovery window can run.
        AcknowledgeLast(session);

        for (var index = 0; index < 3; index++)
        {
            harness.Tick();
            AcknowledgeLast(session);
        }

        Assert.False(observer.IsSlowClient);
        Assert.Equal(2, observer.Policy.RadiusChunks);
    }

    [Fact]
    public async Task A_coalesced_attempt_counts_toward_the_recovery_window()
    {
        using var harness = new RuntimeHarness(
            radiusChunks: 2,
            flowPolicy: new SnapshotClientFlowPolicy
            {
                SlowClientBacklogSnapshots = 1,
                SlowClientIntervalTicks = 2,
                MinimumRadiusChunks = 1,
                SlowClientRecoveryBuilds = 2,
            });

        _ = harness.SpawnPlayer();
        JoinedSession session = await harness.JoinAsync();

        // Two unacknowledged snapshots put the backlog over the threshold and reduce the radius.
        harness.Tick();
        harness.Tick();

        Assert.True(harness.Interest.TryGetObserver(session.Id, out ObserverInterest observer));
        Assert.True(observer.IsSlowClient);
        Assert.Equal(1, observer.Policy.RadiusChunks);

        TryAcknowledgeNewest(session);

        var coalescedBefore = harness.Metrics.SnapshotsCoalescedCount;

        // The window is two attempts, and with a two-tick cadence at least one of them coalesces: the hint of
        // a skipped build still reports the backlog measured on that tick, so it fills the window too. If only
        // encoded snapshots counted, the radius would still be reduced here.
        for (var index = 0; index < 2; index++)
        {
            harness.Tick();
            TryAcknowledgeNewest(session);
        }

        Assert.True(
            harness.Metrics.SnapshotsCoalescedCount > coalescedBefore,
            "the window did not exercise a coalesced attempt, so this test proves nothing about skips.");
        Assert.False(observer.IsSlowClient);
        Assert.Equal(2, observer.Policy.RadiusChunks);
    }

    [Fact]
    public async Task The_reconnect_advisory_is_logged_once_per_observer()
    {
        var loggerFactory = new RecordingLoggerFactory();
        using var harness = new RuntimeHarness(aliasCapacity: 1, loggerFactory: loggerFactory);

        // The NPC is created first and takes the only alias, so the observer's own player has none and the
        // hint asks for a reconnect on every build it produces.
        _ = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        _ = harness.SpawnPlayer();
        _ = await harness.JoinAsync();

        harness.Tick();
        harness.Tick();
        harness.Tick();

        string[] advisories =
        [
            .. loggerFactory.Messages.Where(
                message => message.Contains("fresh session", StringComparison.Ordinal)),
        ];

        // The condition is permanent, so an unmetered log would emit at the tick rate for the whole session.
        Assert.Single(advisories);
    }

    private sealed class RecordingLoggerFactory : ILoggerFactory
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this);

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }

        private sealed class RecordingLogger : ILogger
        {
            private readonly RecordingLoggerFactory _owner;

            public RecordingLogger(RecordingLoggerFactory owner) => _owner = owner;

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (logLevel < LogLevel.Warning)
                {
                    return;
                }

                lock (_owner.Messages)
                {
                    _owner.Messages.Add(formatter(state, exception));
                }
            }
        }
    }

    private static void AcknowledgeLast(JoinedSession session)
    {
        SnapshotReadResult last = SnapshotCodec.Read(new ReadOnlySequence<byte>(session.Snapshots[^1]));

        Assert.True(session.Actor.Observer.AcknowledgeSnapshot(last.Header.SnapshotSequence));
    }

    private static void TryAcknowledgeNewest(JoinedSession session)
    {
        SnapshotReadResult last = SnapshotCodec.Read(new ReadOnlySequence<byte>(session.Snapshots[^1]));

        // A coalesced build produces no snapshot, so the newest payload may already be acknowledged; that is
        // not a failure, it is the point of the coalescing.
        _ = session.Actor.Observer.AcknowledgeSnapshot(last.Header.SnapshotSequence);
    }

    private static SnapshotReadResult DecodeLast(JoinedSession session) =>
        SnapshotCodec.Read(new ReadOnlySequence<byte>(session.Snapshots[^1]));
}
