using CryBits.Client.Commands;
using CryBits.Client.Content;
using CryBits.Client.Events;
using CryBits.Client.Prediction;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Catalogs;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Rendering.Views;
using CryBits.Testing;

namespace CryBits.Client.Tests.Prediction;

/// <summary>The product client builds, feeds, and reconciles its own prediction queue.</summary>
public sealed class PredictionWiringTests
{
    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly ContentSnapshot Content = ClientContentFixture.Snapshot();

    [Fact]
    public void Runtime_CreatesPredictionFromContentWhenTheLocalPlayerSpawns()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var runtime = new ClientRuntime(sync, content: () => Content);

        var result = runtime.ApplySnapshot(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, Local, 4, 6)],
                    map: ClientContentFixture.Map
                )
            )
        );

        Assert.True(result.Applied);
        var prediction = Assert.IsType<PredictionQueue>(runtime.Prediction);
        Assert.NotEqual(EntityHandle.None, prediction.Actor);
        Assert.Equal(new TilePosition(4, 6), prediction.AuthoritativePosition.Tile);
        Assert.Equal(new TilePosition(4, 6), prediction.Position.Tile);

        prediction.Predict(PendingCommand.Move(1, Heading.Right, MovementMode.Walk));
        Assert.Equal(
            new WorldPosition((4 * WorldUnits.PerTile) + 512 + 64, (6 * WorldUnits.PerTile) + 512),
            prediction.Position.World
        );
    }

    [Fact]
    public void Runtime_ReplacesPredictionWhenTheMapChanges()
    {
        var world = new ReplicaWorld();
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var runtime = new ClientRuntime(sync, content: () => Content);
        MapId other = new(Guid.Parse("99999999-9999-4999-8999-999999999999"));

        runtime.ApplySnapshot(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    spawns: [SnapshotFactory.PlayerSpawn(7, Local, 4, 6)],
                    map: ClientContentFixture.Map
                )
            )
        );
        var first = Assert.IsType<PredictionQueue>(runtime.Prediction);

        // A delta for the same player now reports the other map; prediction must start fresh there.
        var moved = runtime.ApplySnapshot(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    2,
                    baselineSequence: 1,
                    updates:
                    [
                        SnapshotFactory.Update(
                            7,
                            ReplicaComponentMask.Position(
                                2,
                                2,
                                (2 * WorldUnits.PerTile) + 512,
                                (2 * WorldUnits.PerTile) + 512,
                                Direction.Down
                            )
                        ),
                    ],
                    map: other
                )
            )
        );

        Assert.True(moved.Applied);
        Assert.NotSame(first, runtime.Prediction);
        Assert.Equal(other, runtime.Prediction!.Position.Map);
        Assert.Equal(new TilePosition(2, 2), runtime.Prediction.Position.Tile);
    }

    [Fact]
    public async Task Session_SendsOneVersionedMoveAndPredictsTheSameSequence()
    {
        await using var fixture = await SessionFixture.StartAsync();
        await fixture.WaitForLocalPlayerAsync();

        var sent = await fixture.Session.Commands.SendMoveAsync(
            Heading.Right,
            run: false,
            TestContext.Current.CancellationToken
        );
        Assert.True(sent.Succeeded, sent.Error);

        var frame = Assert.Single(fixture.Connection.Sends, candidate => candidate.MessageId == MessageIds.Move);
        Assert.True(MessageRegistry.TryRead(MessageIds.Move, frame.Payload, out var decoded));
        var move = Assert.IsType<Move>(decoded);
        Assert.Equal(1u, frame.Sequence);
        Assert.Equal(1u, move.Sequence);
        Assert.Equal(Heading.Right.Value, move.Heading);
        Assert.Equal(MovementMode.Walk, move.Mode);

        var prediction = Assert.IsType<PredictionQueue>(fixture.Runtime.Prediction);
        var pending = Assert.Single(prediction.Unacked);
        Assert.Equal(move.Sequence, pending.Sequence);
        Assert.Equal(Heading.Right, new Heading(pending.Heading));
        Assert.Equal(fixture.StartWorld.X + 64, prediction.Position.World.X);
    }

    [Fact]
    public async Task Session_ReconcilesAcknowledgedAndRejectedMoveInput()
    {
        await using var fixture = await SessionFixture.StartAsync();
        await fixture.WaitForLocalPlayerAsync();
        var events = fixture.Runtime.Events.Subscribe();

        Assert.True(
            (
                await fixture.Session.Commands.SendMoveAsync(
                    Heading.Right,
                    run: false,
                    TestContext.Current.CancellationToken
                )
            ).Succeeded
        );

        // The server confirms sequence 1 at the predicted position.
        var predicted = fixture.StartWorld with { X = fixture.StartWorld.X + 64 };
        fixture.EnqueueSnapshot(
            SnapshotFactory.Encode(
                2,
                baselineSequence: 1,
                ackInputSequence: 1,
                serverTick: 101,
                updates:
                [
                    SnapshotFactory.Update(
                        7,
                        ReplicaComponentMask.Position(4, 6, predicted.X, predicted.Y, Direction.Right)
                    ),
                ],
                map: ClientContentFixture.Map
            )
        );
        await fixture.WaitUntilAsync(
            () => fixture.Runtime.Prediction!.Unacked.Count == 0,
            "the acknowledged move was never retired"
        );

        Assert.Equal(predicted, fixture.Runtime.Prediction!.Position.World);
        Assert.Equal(1u, fixture.Runtime.Prediction.LastAckedSequence);

        // The next input is predicted and then refused; it is retired and the picture returns to the server.
        Assert.True(
            (
                await fixture.Session.Commands.SendMoveAsync(
                    Heading.Right,
                    run: false,
                    TestContext.Current.CancellationToken
                )
            ).Succeeded
        );
        Assert.Single(fixture.Runtime.Prediction.Unacked);
        fixture.EnqueueRaw(
            ChannelKind.Control,
            MessageIds.ModuleEvent,
            MessageChannel.Control,
            Encode(
                ModuleFrames.Event(
                    new CommandRejectedEvent(
                        new EntityHandle(7, 1),
                        2,
                        CommandRejectionReason.InvalidState,
                        new Tick(102)
                    )
                )
            )
        );
        await fixture.WaitUntilAsync(
            () => fixture.Runtime.Prediction!.Unacked.Count == 0,
            "the refused move was never retired"
        );

        Assert.Equal(predicted, fixture.Runtime.Prediction.Position.World);
        Assert.True(events.TryRead(out var rejected));
        // Other events may precede it (spawns from the keyframe).
        while (rejected is not CommandRejectedRaised && events.TryRead(out var next))
        {
            rejected = next;
        }

        Assert.IsType<CommandRejectedRaised>(rejected);
        Assert.Equal((int)CommandRejectionReason.InvalidState, rejected.Detail);
    }

    private static byte[] Encode<T>(T message)
        where T : struct
    {
        var payload = new System.Buffers.ArrayBufferWriter<byte>(64);
        Assert.True(MessageRegistry.TryWrite(MessageIds.ModuleEvent, message, payload));
        return payload.WrittenSpan.ToArray();
    }

    private sealed class SessionFixture : IAsyncDisposable
    {
        private SessionFixture(FakeClientConnection connection, LiveClientSession session)
        {
            Connection = connection;
            Session = session;
        }

        public FakeClientConnection Connection { get; }

        public LiveClientSession Session { get; }

        public ClientRuntime Runtime => Session.Runtime;

#pragma warning disable CA1822 // Public API keeps its instance signature.
        public WorldPosition StartWorld => new((4 * WorldUnits.PerTile) + 512, (6 * WorldUnits.PerTile) + 512);

        public static async Task<SessionFixture> StartAsync()
        {
            var factory = new ScriptedConnectionFactory();
            var connection = factory.Enqueue();
            connection.Enqueue(
                MessageIds.ServerHello,
                MessageChannel.Control,
                new ServerHello(
                    Guid.Parse("66666666-6666-6666-6666-666666666666"),
                    30,
                    30,
                    ContentHash.FromUtf8("manifest"),
                    0,
                    (ulong)ProtocolCapabilities.Snapshots
                )
            );
            var characterId = Local.Value;
            var characters = new CharacterSummary[8];
            characters[0] = new CharacterSummary(
                characterId,
                "Hero",
                Guid.Parse("77777777-7777-7777-7777-777777777777"),
                1
            );
            for (var index = 1; index < characters.Length; index++)
            {
                characters[index] = new CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
            }

            connection.Enqueue(
                MessageIds.AuthResult,
                MessageChannel.Control,
                new AuthResult(Guid.Parse("33333333-3333-3333-3333-333333333333"), [.. characters], 0)
            );
            connection.Enqueue(
                MessageIds.ContentManifest,
                MessageChannel.Control,
                new ContentManifest(
                    ClientContentFixture.Revision.Value,
                    1,
                    ContentHash.FromUtf8("manifest"),
                    HostTestKit.Zone
                )
            );

            var cache = new ContentCache();
            var active = new ActiveContent();
            var loader = new FixtureLoader(cache);
            var world = new ReplicaWorld();
            var runtime = new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty), content: () =>
                active.Snapshot ?? Content
            );
            var session = new LiveClientSession(
                factory,
                loader,
                runtime,
                new ClientUiLocalPlayer(),
                HostTestKit.OnlineOptions(),
                cache: cache,
                activeContent: active
            );

            Assert.True(
                (await session.Accounts.LoginAsync("hero", "secret", TestContext.Current.CancellationToken)).Succeeded
            );
            var selected = await session.Characters.SelectCharacterAsync(
                characterId.ToString("D"),
                TestContext.Current.CancellationToken
            );
            Assert.True(selected.Succeeded, selected.Error);
            return new SessionFixture(connection, session);
        }
#pragma warning restore CA1822

        public void EnqueueSnapshot(byte[] payload) =>
            EnqueueRaw(ChannelKind.Snapshots, 0, MessageChannel.Snapshots, payload);

        public void EnqueueRaw(ChannelKind channel, ushort messageId, MessageChannel messageChannel, byte[] payload) =>
            Connection.EnqueueRaw(channel, messageId, messageChannel, payload);

        public async Task WaitForLocalPlayerAsync()
        {
            EnqueueSnapshot(
                SnapshotFactory.Encode(
                    1,
                    keyframe: true,
                    serverTick: 100,
                    spawns: [SnapshotFactory.PlayerSpawn(7, Local, 4, 6)],
                    map: ClientContentFixture.Map
                )
            );
            await WaitUntilAsync(
                () => Runtime.Prediction is not null,
                "the keyframe never created the local prediction"
            );
        }

        public async Task WaitUntilAsync(Func<bool> condition, string detail)
        {
            var deadline = TimeProvider.System.GetTimestamp() + TimeProvider.System.TimestampFrequency * 10;

            while (TimeProvider.System.GetTimestamp() < deadline)
            {
                Session.Pump();
                if (condition())
                {
                    return;
                }

                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            throw new TimeoutException(detail);
        }

        public ValueTask DisposeAsync() => Session.DisposeAsync();
    }

    private sealed class FixtureLoader : IContentSnapshotLoader
    {
        private readonly ContentCache _cache;
        private readonly byte[] _bundle = "client-content-fixture"u8.ToArray();

        public FixtureLoader(ContentCache cache)
        {
            _cache = cache;
        }

        public Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
        {
            var hash = ContentHash.From(_bundle);
            Assert.True(_cache.Store(revision, hash, _bundle).Success);
            return Task.FromResult(ContentSnapshotLoadResult.Ok(Content, hash));
        }
    }
}
