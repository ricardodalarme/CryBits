using CryBits.Client.Chat;
using CryBits.Client.Combat;
using CryBits.Client.Commands;
using CryBits.Client.Events;
using CryBits.Client.Party;
using CryBits.Client.Prediction;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Client.Shops;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Party;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Events;

/// <summary>The immutable event stream and the snapshot-sourced facts the runtime publishes.</summary>
public sealed class ClientEventStreamTests
{
    private static readonly EntityKey Local = SnapshotFactory.NewKey(0x01);

    [Fact]
    public void TwoReaders_SeeEveryEventInTheSameOrder()
    {
        var stream = new ClientEventStream();
        var first = stream.Subscribe();
        var second = stream.Subscribe();

        stream.Publish(ChatRaised.Create(1, Local, ChatChannel.Local, "one"));
        stream.Publish(ChatRaised.Create(2, Local, ChatChannel.Local, "two"));
        stream.Publish(ChatRaised.Create(3, Local, ChatChannel.Local, "three"));

        var firstEvents = new List<ClientEvent>();
        var secondEvents = new List<ClientEvent>();

        Assert.Equal(3, first.Drain(firstEvents));
        Assert.Equal(3, second.Drain(secondEvents));
        Assert.Equal(firstEvents, secondEvents);
        Assert.Equal([1ul, 2ul, 3ul], firstEvents.Select(static item => item.ServerTick));
        Assert.Equal(0, first.PendingCount);
    }

    [Fact]
    public void Readers_AreIndependentCursors()
    {
        var stream = new ClientEventStream();
        var reader = stream.Subscribe();

        stream.Publish(EntityMovedRaised.Create(1, Local));
        Assert.True(reader.TryRead(out var first));
        Assert.False(reader.TryRead(out _));

        stream.Publish(EntityDiedRaised.Create(2, Local, EntityKey.Empty));
        Assert.True(reader.TryRead(out var second));

        Assert.IsType<EntityMovedRaised>(first);
        Assert.IsType<EntityDiedRaised>(second);
    }

    [Fact]
    public void ASlowReader_SkipsToTheOldestRetainedEventAndCountsTheGap()
    {
        var stream = new ClientEventStream(capacity: 2);
        var reader = stream.Subscribe();

        for (var tick = 1; tick <= 5; tick++)
        {
            stream.Publish(EntityMovedRaised.Create((ulong)tick, Local));
        }

        Assert.True(reader.HasOverflowed);
        Assert.True(reader.TryRead(out var first));
        Assert.Equal(4ul, first.ServerTick);

        var drained = new List<ClientEvent>();
        Assert.Equal(1, reader.Drain(drained));
        Assert.Equal(5ul, drained[0].ServerTick);
        Assert.Equal(3, reader.DroppedEvents);
    }

    [Fact]
    public void SubscribeFrom_ClampsToTheRetainedWindow()
    {
        var stream = new ClientEventStream(capacity: 2);
        for (var tick = 1; tick <= 4; tick++)
        {
            stream.Publish(EntityMovedRaised.Create((ulong)tick, Local));
        }

        var reader = stream.SubscribeFrom(0);
        var drained = new List<ClientEvent>();

        Assert.Equal(2, reader.Drain(drained));
        Assert.Equal(3ul, drained[0].ServerTick);
        Assert.Equal(2, reader.DroppedEvents);
    }

    [Fact]
    public void Clear_KeepsTheSequenceMonotonicSoAnUnDrainedReaderContinues()
    {
        var stream = new ClientEventStream();
        var reader = stream.Subscribe();
        stream.Publish(EntityMovedRaised.Create(1, Local));

        stream.Clear();
        stream.Publish(EntityMovedRaised.Create(9, Local));

        // The absolute sequence is not rewound: the reader at zero clamps past the cleared event,
        // counts the gap, and reads the event published after the clear instead of stalling forever.
        Assert.Equal(2, stream.PublishedEvents);
        Assert.True(reader.HasOverflowed);
        Assert.True(reader.TryRead(out var after));
        Assert.Equal(9ul, after.ServerTick);
        Assert.Equal(1, reader.DroppedEvents);
    }

    [Fact]
    public void Clear_AfterADrain_PublishesTheNextEventToTheSameReader()
    {
        var stream = new ClientEventStream();
        var reader = stream.Subscribe();
        stream.Publish(EntityMovedRaised.Create(1, Local));

        var first = new List<ClientEvent>();
        Assert.Equal(1, reader.Drain(first));

        // The reader consumed everything before the clear, so the clear removes nothing it has not seen.
        // The next publish must reach it: rewinding PublishedEvents to zero would leave it parked at 1.
        stream.Clear();
        stream.Publish(EntityMovedRaised.Create(2, Local));

        var second = new List<ClientEvent>();
        Assert.Equal(1, reader.Drain(second));
        Assert.Equal(2ul, second[0].ServerTick);
        Assert.Equal(0, reader.DroppedEvents);
        Assert.Equal(0, reader.PendingCount);
    }

    [Fact]
    public void ClientEvent_KeepsKindSpecificPayloads()
    {
        var item = Guid.Parse("12345678-1234-4234-8234-123456789abc");
        var shop = Assert.IsType<ShopRaised>(
            ShopRaised.Create(7, Local, new ContentId<CryBits.Content.Definitions.ItemDefinition>(item), 3, 90)
        );
        var damage = Assert.IsType<DamageRaised>(
            DamageRaised.Create(8, Local, SnapshotFactory.NewKey(0x02), 12, critical: true)
        );
        var party = Assert.IsType<PartyRaised>(PartyRaised.Create(9, Local, PartyChangeKind.Joined));

        Assert.Equal(3, shop.Amount);
        Assert.Equal(90, shop.Price);
        Assert.Equal(item, shop.Item.Value);
        Assert.True(shop.Bought);
        Assert.Equal(HitOutcome.Critical, damage.Outcome);
        Assert.Equal(PartyChangeKind.Joined, party.Change);
    }

    [Fact]
    public void Runtime_PublishesSnapshotFactsInApplyOrder()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var runtime = new ClientRuntime(sync, prediction: null);
        var reader = runtime.Events.Subscribe();

        runtime.ApplySnapshot(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    serverTick: 100,
                    spawns: [SnapshotFactory.PlayerSpawn(7, Local, 1, 1)]
                )
            )
        );

        runtime.ApplySnapshot(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    2,
                    baselineSequence: 1,
                    serverTick: 110,
                    updates:
                    [
                        SnapshotFactory.Update(
                            7,
                            ReplicaComponentMask.Position(2, 2, (2 * 1024) + 512, (2 * 1024) + 512, Direction.Down)
                        ),
                    ]
                )
            )
        );

        runtime.ApplySnapshot(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    3,
                    baselineSequence: 2,
                    serverTick: 120,
                    updates: [SnapshotFactory.Update(7, ReplicaComponentMask.Vitals(0, 0, 100, 50))]
                )
            )
        );

        runtime.ApplySnapshot(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(4, baselineSequence: 3, serverTick: 130, despawns: [SnapshotFactory.Despawn(7)])
            )
        );

        var events = new List<ClientEvent>();
        Assert.Equal(3, reader.Drain(events));

        // Losing all health publishes nothing: the server's death event is the one report of it.
        Assert.Equal(
            new[] { typeof(EntitySpawnedRaised), typeof(EntityMovedRaised), typeof(EntityDespawnedRaised) },
            events.Select(static item => item.GetType())
        );
        Assert.Equal(new ulong[] { 100, 110, 130 }, events.Select(static item => item.ServerTick));
        Assert.All(events, item => Assert.Equal(Local, item.Subject));
    }

    [Fact]
    public void Runtime_KeyframeOverANonEmptyReplica_PublishesResetBeforeTheSpawns()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var runtime = new ClientRuntime(sync);
        var reader = runtime.Events.Subscribe();

        var oldFirst = SnapshotFactory.NewKey(0x11);
        var oldSecond = SnapshotFactory.NewKey(0x12);
        var newcomer = SnapshotFactory.NewKey(0x13);

        runtime.ApplySnapshot(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns:
                    [
                        SnapshotFactory.PlayerSpawn(7, oldFirst, 1, 1),
                        SnapshotFactory.PlayerSpawn(8, oldSecond, 2, 2),
                    ]
                )
            )
        );

        reader.Drain([]);

        // A keyframe replaces the live set without a despawn per dropped entity. The stream must tell the
        // UI to rebuild before it sees the new spawns, or the UI keeps ghosts of the old entities.
        runtime.ApplySnapshot(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    2,
                    keyframe: true,
                    serverTick: 200,
                    spawns: [SnapshotFactory.PlayerSpawn(9, newcomer, 5, 5)]
                )
            )
        );

        var events = new List<ClientEvent>();
        Assert.Equal(2, reader.Drain(events));

        Assert.Equal(
            new[] { typeof(ReplicaResetRaised), typeof(EntitySpawnedRaised) },
            events.Select(static item => item.GetType())
        );
        Assert.Equal(200ul, events[0].ServerTick);
        Assert.Equal(EntityKey.Empty, events[0].Subject);
        Assert.Equal(newcomer, events[1].Subject);

        // The replica already holds the new set when the reset is published: both old entities are gone.
        Assert.Equal(1, world.Count);
        Assert.False(world.TryGet(oldFirst, out _));
        Assert.False(world.TryGet(oldSecond, out _));
        Assert.True(world.TryGet(newcomer, out _));
    }

    [Fact]
    public void Runtime_SupersededSnapshotPublishesNothing()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var runtime = new ClientRuntime(sync);
        var reader = runtime.Events.Subscribe();
        var keyframe = SnapshotFactory.Encode(5, keyframe: true, spawns: [SnapshotFactory.PlayerSpawn(7, Local, 1, 1)]);
        runtime.ApplySnapshot(SnapshotFactory.Decode(keyframe));

        var drained = new List<ClientEvent>();
        reader.Drain(drained);
        runtime.ApplySnapshot(SnapshotFactory.Decode(keyframe));

        Assert.Equal(0, reader.Drain([]));
        Assert.Single(drained);
    }

    [Fact]
    public void Runtime_ReconcilesTheLocalPredictionFromTheSnapshotPlacement()
    {
        var rules = new MovementRules(
            walkUnitsPerTick: 256,
            runUnitsPerTick: 512,
            diagonalCostNumerator: 2,
            diagonalCostDenominator: 2
        );
        var start = new Position(
            new MapId(Guid.Parse("55555555-5555-4555-8555-555555555555")),
            new WorldPosition(512, 512),
            Direction.Right
        );

        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var prediction = new PredictionQueue(new EntityHandle(1, 1), start, new OpenFloor(), rules);
        var runtime = new ClientRuntime(sync, prediction);

        var result = runtime.ApplySnapshot(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    ackInputSequence: 3,
                    spawns: [SnapshotFactory.PlayerSpawn(7, Local, 4, 6)]
                )
            )
        );

        Assert.True(result.Applied);
        Assert.Equal(new TilePosition(4, 6), prediction.AuthoritativePosition.Tile);
        Assert.Equal(new TilePosition(4, 6), prediction.Position.Tile);
    }

    [Fact]
    public void Runtime_CommandRejectionIsPublishedAndRetiresTheCommand()
    {
        var rules = new MovementRules(
            walkUnitsPerTick: 256,
            runUnitsPerTick: 512,
            diagonalCostNumerator: 2,
            diagonalCostDenominator: 2
        );
        var start = new Position(
            new MapId(Guid.Parse("55555555-5555-4555-8555-555555555555")),
            new WorldPosition(512, 512),
            Direction.Right
        );

        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var prediction = new PredictionQueue(new EntityHandle(1, 1), start, new OpenFloor(), rules);
        var runtime = new ClientRuntime(sync, prediction);
        var reader = runtime.Events.Subscribe();
        prediction.Predict(PendingCommand.Move(4, Contracts.Movement.Free.Heading.Right, MovementMode.Walk));

        var removed = runtime.ApplyCommandRejection(
            new CommandRejectedEvent(new EntityHandle(1, 1), 4, CommandRejectionReason.InvalidState, new Tick(42))
        );

        Assert.True(removed);
        Assert.True(reader.TryRead(out var rejected));
        Assert.IsType<CommandRejectedRaised>(rejected);
        Assert.Equal(42ul, rejected.ServerTick);
        Assert.Equal(CommandRejectionReason.InvalidState, Assert.IsType<CommandRejectedRaised>(rejected).Reason);
        Assert.Empty(prediction.Unacked);

        runtime.ApplyCommandRejection(
            new CommandRejectedEvent(
                new EntityHandle(1, 1),
                5,
                CommandRejectionReason.Custom,
                new Tick(43),
                RefusalText.From("mining.too_hard")
            )
        );

        Assert.True(reader.TryRead(out var own));
        Assert.Equal("mining.too_hard", Assert.IsType<CommandRejectedRaised>(own).Message);
    }

    [Fact]
    public void Runtime_ForwardsDecodedServerFacts()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var runtime = new ClientRuntime(sync);
        var reader = runtime.Events.Subscribe();

        runtime.Publish(ChatRaised.Create(11, Local, ChatChannel.Global, "hello"));

        Assert.True(reader.TryRead(out var chat));
        var chatRaised = Assert.IsType<ChatRaised>(chat);
        Assert.Equal("hello", chatRaised.Message);
        Assert.Equal(ChatChannel.Global, chatRaised.Channel);
    }

    [Fact]
    public void Runtime_ResetClearsTheStreamAndEveryDerivedTable()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var runtime = new ClientRuntime(sync);
        var reader = runtime.Events.Subscribe();
        runtime.ApplySnapshot(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(1, keyframe: true, spawns: [SnapshotFactory.PlayerSpawn(7, Local, 1, 1)])
            )
        );

        var start = new Position(
            new MapId(Guid.Parse("55555555-5555-4555-8555-555555555555")),
            new WorldPosition(512, 512),
            Direction.Right
        );
        runtime.Reset(start);

        Assert.Equal(0, world.Count);
        Assert.Equal(1, runtime.Events.PublishedEvents);
        Assert.False(reader.TryRead(out _));
        Assert.Equal(1, reader.DroppedEvents);
    }

    [Fact]
    public void Stream_RejectsNonPositiveCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClientEventStream(0));
    }

    private sealed class OpenFloor : Contracts.Movement.Free.IWallGrid
    {
        public bool IsSolid(TilePosition tile) => false;
    }
}
