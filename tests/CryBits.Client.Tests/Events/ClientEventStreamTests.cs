using CryBits.Client.Runtime;
using CryBits.Client.Runtime.Diagnostics;
using CryBits.Client.Runtime.Events;
using CryBits.Client.Runtime.Input;
using CryBits.Client.Runtime.Prediction;
using CryBits.Client.Runtime.Replication;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Presentation.Views;
using CryBits.Protocol.Snapshots;
using CryBits.Simulation.Contracts.Commands;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;

namespace CryBits.Client.Tests.Events;

/// <summary>The immutable event stream and the snapshot-sourced facts the runtime publishes.</summary>
public sealed class ClientEventStreamTests
{
    private static readonly EntityKey Local = SnapshotFactory.NewKey(0x01);

    [Fact]
    public void TwoReaders_SeeEveryEventInTheSameOrder()
    {
        var stream = new ClientEventStream();
        ClientEventReader first = stream.Subscribe();
        ClientEventReader second = stream.Subscribe();

        stream.Publish(ClientEvent.Chat(1, Local, ChatChannel.Local, "one"));
        stream.Publish(ClientEvent.Chat(2, Local, ChatChannel.Local, "two"));
        stream.Publish(ClientEvent.Chat(3, Local, ChatChannel.Local, "three"));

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
        ClientEventReader reader = stream.Subscribe();

        stream.Publish(ClientEvent.EntityMoved(1, Local));
        Assert.True(reader.TryRead(out ClientEvent first));
        Assert.False(reader.TryRead(out _));

        stream.Publish(ClientEvent.EntityDied(2, Local, EntityKey.Empty));
        Assert.True(reader.TryRead(out ClientEvent second));

        Assert.Equal(ClientEventKind.EntityMoved, first.Kind);
        Assert.Equal(ClientEventKind.EntityDied, second.Kind);
    }

    [Fact]
    public void ASlowReader_SkipsToTheOldestRetainedEventAndCountsTheGap()
    {
        var stream = new ClientEventStream(capacity: 2);
        ClientEventReader reader = stream.Subscribe();

        for (var tick = 1; tick <= 5; tick++)
        {
            stream.Publish(ClientEvent.EntityMoved((ulong)tick, Local));
        }

        Assert.True(reader.HasOverflowed);
        Assert.True(reader.TryRead(out ClientEvent first));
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
            stream.Publish(ClientEvent.EntityMoved((ulong)tick, Local));
        }

        ClientEventReader reader = stream.SubscribeFrom(0);
        var drained = new List<ClientEvent>();

        Assert.Equal(2, reader.Drain(drained));
        Assert.Equal(3ul, drained[0].ServerTick);
        Assert.Equal(2, reader.DroppedEvents);
    }

    [Fact]
    public void Clear_ResetsTheStreamForEveryReader()
    {
        var stream = new ClientEventStream();
        ClientEventReader reader = stream.Subscribe();
        stream.Publish(ClientEvent.EntityMoved(1, Local));

        stream.Clear();
        stream.Publish(ClientEvent.EntityMoved(9, Local));

        Assert.Equal(1, stream.PublishedEvents);
        Assert.True(reader.TryRead(out ClientEvent after));
        Assert.Equal(9ul, after.ServerTick);
    }

    [Fact]
    public void ClientEvent_KeepsKindSpecificPayloads()
    {
        Guid item = Guid.Parse("12345678-1234-4234-8234-123456789abc");
        ClientEvent shop = ClientEvent.Shop(7, Local, new ContentId<CryBits.Content.Definitions.ItemDefinition>(item), 3, 90);
        ClientEvent damage = ClientEvent.Damage(8, Local, SnapshotFactory.NewKey(0x02), 12, critical: true);
        ClientEvent party = ClientEvent.Party(9, Local, PartyChangeKind.Joined);

        Assert.Equal(3, shop.Amount);
        Assert.Equal(90, shop.Price);
        Assert.Equal(item, shop.Item.Value);
        Assert.True(damage.Detail == 1);
        Assert.Equal((int)PartyChangeKind.Joined, party.Detail);
        Assert.Equal(ClientEventKind.Shop, shop.Kind);
    }

    [Fact]
    public void Runtime_PublishesSnapshotFactsInApplyOrder()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var diagnostics = new ClientDiagnostics();
        var runtime = new ClientRuntime(sync, prediction: null, diagnostics: diagnostics);
        ClientEventReader reader = runtime.Events.Subscribe();

        runtime.ApplySnapshot(SnapshotFactory.Decode(SnapshotFactory.Encode(
            1,
            keyframe: true,
            serverTick: 100,
            spawns: [SnapshotFactory.PlayerSpawn(7, Local, 1, 1)])));

        runtime.ApplySnapshot(SnapshotFactory.Decode(SnapshotFactory.Encode(
            2,
            baselineSequence: 1,
            serverTick: 110,
            updates: [SnapshotFactory.Update(7, ReplicaComponentMask.Position(2, 2, (2 * 1024) + 512, (2 * 1024) + 512, Direction.Down))])));

        runtime.ApplySnapshot(SnapshotFactory.Decode(SnapshotFactory.Encode(
            3,
            baselineSequence: 2,
            serverTick: 120,
            updates: [SnapshotFactory.Update(7, ReplicaComponentMask.Vitals(0, 0, 100, 50))])));

        runtime.ApplySnapshot(SnapshotFactory.Decode(SnapshotFactory.Encode(
            4,
            baselineSequence: 3,
            serverTick: 130,
            despawns: [SnapshotFactory.Despawn(7)])));

        var events = new List<ClientEvent>();
        Assert.Equal(4, reader.Drain(events));

        Assert.Equal(
            new[] { ClientEventKind.EntitySpawned, ClientEventKind.EntityMoved, ClientEventKind.EntityDied, ClientEventKind.EntityDespawned },
            events.Select(static item => item.Kind));
        Assert.Equal(new ulong[] { 100, 110, 120, 130 }, events.Select(static item => item.ServerTick));
        Assert.All(events, item => Assert.Equal(Local, item.Subject));
        Assert.Equal(4, diagnostics.Capture(0, 0).SnapshotsApplied);
    }

    [Fact]
    public void Runtime_SupersededSnapshotPublishesNothing()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var runtime = new ClientRuntime(sync);
        ClientEventReader reader = runtime.Events.Subscribe();
        byte[] keyframe = SnapshotFactory.Encode(
            5,
            keyframe: true,
            spawns: [SnapshotFactory.PlayerSpawn(7, Local, 1, 1)]);
        runtime.ApplySnapshot(SnapshotFactory.Decode(keyframe));

        var drained = new List<ClientEvent>();
        reader.Drain(drained);
        runtime.ApplySnapshot(SnapshotFactory.Decode(keyframe));

        Assert.Equal(0, reader.Drain(new List<ClientEvent>()));
        Assert.Single(drained);
    }

    [Fact]
    public void Runtime_ReconcilesTheLocalPredictionFromTheSnapshotPlacement()
    {
        var rules = new MovementRules(walkUnitsPerTick: 256, runUnitsPerTick: 512, diagonalCostNumerator: 2, diagonalCostDenominator: 2);
        var start = new Position(
            new MapId(Guid.Parse("55555555-5555-4555-8555-555555555555")),
            TilePosition.Zero,
            new WorldPosition(512, 512),
            Direction.Right);

        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var prediction = new PredictionQueue(new EntityHandle(1, 1), start, new CryBits.Client.Tests.Prediction.FakeCollision(), rules);
        var runtime = new ClientRuntime(sync, prediction);

        SnapshotSyncResult result = runtime.ApplySnapshot(SnapshotFactory.Decode(SnapshotFactory.Encode(
            1,
            keyframe: true,
            ackInputSequence: 3,
            spawns: [SnapshotFactory.PlayerSpawn(7, Local, 4, 6)])));

        Assert.True(result.Applied);
        Assert.Equal(new TilePosition(4, 6), prediction.AuthoritativePosition.Tile);
        Assert.Equal(new TilePosition(4, 6), prediction.Position.Tile);
    }

    [Fact]
    public void Runtime_CommandRejectionIsPublishedAndRetiresTheCommand()
    {
        var rules = new MovementRules(walkUnitsPerTick: 256, runUnitsPerTick: 512, diagonalCostNumerator: 2, diagonalCostDenominator: 2);
        var start = new Position(
            new MapId(Guid.Parse("55555555-5555-4555-8555-555555555555")),
            TilePosition.Zero,
            new WorldPosition(512, 512),
            Direction.Right);

        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var prediction = new PredictionQueue(new EntityHandle(1, 1), start, new CryBits.Client.Tests.Prediction.FakeCollision(), rules);
        var runtime = new ClientRuntime(sync, prediction);
        ClientEventReader reader = runtime.Events.Subscribe();
        prediction.Enqueue(PendingCommand.Move(4, Direction.Right, MovementMode.Walk));

        bool removed = runtime.ApplyCommandRejection(
            new CommandRejectedEvent(new EntityHandle(1, 1), 4, CommandRejectionReason.InvalidState, new Tick(42)));

        Assert.True(removed);
        Assert.True(reader.TryRead(out ClientEvent rejected));
        Assert.Equal(ClientEventKind.CommandRejected, rejected.Kind);
        Assert.Equal(42ul, rejected.ServerTick);
        Assert.Equal((int)CommandRejectionReason.InvalidState, rejected.Detail);
        Assert.Equal(0, prediction.UnackedCount);
    }

    [Fact]
    public void Runtime_ForwardsDecodedServerFacts()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var runtime = new ClientRuntime(sync);
        ClientEventReader reader = runtime.Events.Subscribe();

        runtime.Publish(ClientEvent.Chat(11, Local, ChatChannel.Global, "hello"));

        Assert.True(reader.TryRead(out ClientEvent chat));
        Assert.Equal(ClientEventKind.Chat, chat.Kind);
        Assert.Equal("hello", chat.Message);
        Assert.Equal(ChatChannel.Global, chat.Channel);
    }

    [Fact]
    public void Runtime_ResetClearsTheStreamAndEveryDerivedTable()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var runtime = new ClientRuntime(sync);
        ClientEventReader reader = runtime.Events.Subscribe();
        runtime.ApplySnapshot(SnapshotFactory.Decode(SnapshotFactory.Encode(
            1,
            keyframe: true,
            spawns: [SnapshotFactory.PlayerSpawn(7, Local, 1, 1)])));

        var start = new Position(
            new MapId(Guid.Parse("55555555-5555-4555-8555-555555555555")),
            TilePosition.Zero,
            new WorldPosition(512, 512),
            Direction.Right);
        runtime.Reset(start);

        Assert.Equal(0, world.Count);
        Assert.Equal(0, runtime.Events.PublishedEvents);
        Assert.False(reader.TryRead(out _));
    }

    [Fact]
    public void Stream_RejectsNonPositiveCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClientEventStream(0));
    }
}
