using System.Buffers;
using CryBits.Client.Commands;
using CryBits.Client.Connection;
using CryBits.Client.Content;
using CryBits.Client.Inventory;
using CryBits.Client.Prediction;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Client.Tests.Replication;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Movement;

/// <summary>The client sends redundant movement inputs on the unreliable fast channel.</summary>
public sealed class MovementFastChannelTests
{
    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public async Task Redundant_unconfirmed_moves_go_in_each_fast_packet_and_actions_stay_reliable()
    {
        var factory = new ScriptedConnectionFactory();
        var connection = factory.Enqueue();
        connection.Enqueue(MessageIds.ServerHello, MessageChannel.Control, ServerHello());
        connection.Enqueue(MessageIds.AuthResult, MessageChannel.Control, AuthResult());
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
        var runtime = new ClientRuntime(new ReplicaSynchronizer(new ReplicaWorld(), ZoneId.Empty), content: () =>
            active.Snapshot ?? ClientContentFixture.Snapshot()
        );
        LiveClientSession session = new(
            factory,
            new FixtureLoader(cache),
            runtime,
            new ClientUiLocalPlayer(),
            HostTestKit.OnlineOptions(),
            modules: HostTestKit.DefaultModules(),
            cache: cache,
            activeContent: active
        );

        Assert.True(
            (await session.Accounts.LoginAsync("hero", "secret", TestContext.Current.CancellationToken)).Succeeded
        );
        Assert.True(
            (
                await session.Characters.SelectCharacterAsync(
                    Local.Value.ToString("D"),
                    TestContext.Current.CancellationToken
                )
            ).Succeeded
        );
        connection.EnqueueRaw(
            ChannelKind.Snapshots,
            0,
            MessageChannel.Snapshots,
            SnapshotFactory.Encode(
                1,
                keyframe: true,
                serverTick: 100,
                spawns: [SnapshotFactory.PlayerSpawn(7, Local, 4, 6)],
                map: ClientContentFixture.Map
            )
        );
        await WaitUntilAsync(() => runtime.Prediction is not null, session);
        Assert.IsType<PredictionQueue>(runtime.Prediction);

        Assert.True(
            (
                await new MovementSender(session.Commands).SendMoveAsync(
                    Heading.Right,
                    run: false,
                    TestContext.Current.CancellationToken
                )
            ).Succeeded
        );
        var first = Assert.Single(connection.RawSends, send => send.Channel == ChannelKind.Movement);
        var firstMoves = DecodeMoves(first.Payload);
        var only = Assert.Single(firstMoves);
        Assert.Equal(1u, only.Sequence);
        Assert.Equal(Heading.Right.Value, only.Heading);

        // The first input is still unconfirmed: the next packet repeats it with the new input.
        Assert.True(
            (
                await new MovementSender(session.Commands).SendMoveAsync(
                    Heading.Down,
                    run: false,
                    TestContext.Current.CancellationToken
                )
            ).Succeeded
        );
        var second = connection.RawSends.Last(send => send.Channel == ChannelKind.Movement);
        var secondMoves = DecodeMoves(second.Payload);
        Assert.Equal([1u, 2u], secondMoves.Select(static move => move.Sequence));
        Assert.Equal([Heading.Right.Value, Heading.Down.Value], secondMoves.Select(static move => move.Heading));

        // A snapshot acknowledging sequence 1 retires it; the next bundle drops it and keeps only newer inputs.
        connection.EnqueueRaw(
            ChannelKind.Snapshots,
            0,
            MessageChannel.Snapshots,
            SnapshotFactory.Encode(
                2,
                baselineSequence: 1,
                ackInputSequence: 1,
                serverTick: 101,
                updates:
                [
                    SnapshotFactory.Update(
                        7,
                        ReplicaComponentMask.Position(
                            4,
                            6,
                            (4 * WorldUnits.PerTile) + 512 + 64,
                            (6 * WorldUnits.PerTile) + 512 + 4,
                            Direction.Down
                        )
                    ),
                ],
                map: ClientContentFixture.Map
            )
        );
        await WaitUntilAsync(() => runtime.Prediction!.LastAckedSequence == 1, session);

        Assert.True(
            (
                await new MovementSender(session.Commands).SendMoveAsync(
                    Heading.Left,
                    run: false,
                    TestContext.Current.CancellationToken
                )
            ).Succeeded
        );
        var third = connection.RawSends.Last(send => send.Channel == ChannelKind.Movement);
        var thirdMoves = DecodeMoves(third.Payload);
        Assert.Equal([2u, 3u], thirdMoves.Select(static move => move.Sequence));
        Assert.Equal([Heading.Down.Value, Heading.Left.Value], thirdMoves.Select(static move => move.Heading));

        // Only the newest four unconfirmed inputs are repeated, so a silent server cannot grow the packet.
        for (var i = 0; i < 3; i++)
        {
            Assert.True(
                (
                    await new MovementSender(session.Commands).SendMoveAsync(
                        Heading.Left,
                        run: false,
                        TestContext.Current.CancellationToken
                    )
                ).Succeeded
            );
        }

        var capped = DecodeMoves(connection.RawSends.Last(send => send.Channel == ChannelKind.Movement).Payload);
        Assert.Equal([3u, 4u, 5u, 6u], capped.Select(static move => move.Sequence));

        // Actions keep using the reliable command channel, not the movement channel.
        Assert.True(
            (
                await new InventorySender(session.Commands).UseItemAsync(0, TestContext.Current.CancellationToken)
            ).Succeeded
        );
        var action = connection.RawSends.Last();
        Assert.Equal(ChannelKind.Commands, action.Channel);
        var frame = FrameCodec.Read(new ReadOnlySequence<byte>(action.Payload));
        Assert.True(frame.Success);
        Assert.Equal(MessageIds.ModuleCommand, frame.Header.MessageId);

        // Redundant frames never exceed the packet's fast-channel budget and never carry duplicates beyond the window.
        Assert.All(connection.RawSends.Where(send => send.Channel == ChannelKind.Movement), send =>
            Assert.InRange(DecodeMoves(send.Payload).Count, 1, 4)
        );
    }

    [Theory]
    [InlineData(ChannelKind.Movement, DeliveryMode.UnreliableSequenced)]
    [InlineData(ChannelKind.Commands, DeliveryMode.ReliableOrdered)]
    public async Task Only_movement_leaves_the_client_unreliably(ChannelKind channel, DeliveryMode delivery)
    {
        var transport = new RecordingSessionChannel();
        await using var connection = new TransportClientConnection(transport);

        await connection.SendFramedAsync(channel, new byte[26], TestContext.Current.CancellationToken);

        Assert.Equal(new SendOptions(channel, delivery), Assert.Single(transport.Sent));
    }

    private sealed class RecordingSessionChannel : ISessionChannel
    {
        public List<SendOptions> Sent { get; } = [];

        public SessionId Id => default;

        public TransportCapabilities Capabilities => default;

        public string? RemoteAddress => null;

        public ConnectionMetrics Metrics => default;

        public TransportCloseReason? CloseReason => null;

        public ValueTask SendAsync(ReadOnlyMemory<byte> payload, SendOptions options, CancellationToken ct)
        {
            Sent.Add(options);
            return ValueTask.CompletedTask;
        }

        public ValueTask<TransportReceiveResult> ReceiveAsync(CancellationToken ct) =>
            throw new NotSupportedException();

        public ValueTask CloseAsync(TransportCloseReason reason) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static List<Move> DecodeMoves(byte[] bundle)
    {
        var moves = new List<Move>();
        ReadOnlySequence<byte> remaining = new(bundle);
        while (remaining.Length > 0)
        {
            var frame = FrameCodec.ReadFirst(remaining, out var consumed);
            Assert.True(frame.Success);
            remaining = consumed >= remaining.Length ? ReadOnlySequence<byte>.Empty : remaining.Slice(consumed);
            Assert.Equal(MessageIds.Move, frame.Header.MessageId);
            Assert.Equal(MessageChannel.Commands, frame.Header.Channel);
            Assert.True(
                MessageRegistry.TryRead(
                    MessageIds.Move,
                    frame.Payload.IsSingleSegment ? frame.Payload.FirstSpan : frame.Payload.ToArray(),
                    out var decoded
                )
            );
            var move = Assert.IsType<Move>(decoded);
            Assert.Equal(frame.Header.Sequence, move.Sequence);
            moves.Add(move);
        }

        Assert.Equal(moves.Count, moves.Select(static move => move.Sequence).Distinct().Count());
        return moves;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, LiveClientSession session)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        while (!condition())
        {
            session.Pump();
            await Task.Delay(5, deadline.Token);
        }
    }

    private static ServerHello ServerHello() =>
        new(
            Guid.Parse("66666666-6666-6666-6666-666666666666"),
            30,
            30,
            ContentHash.FromUtf8("manifest"),
            0,
            (ulong)ProtocolCapabilities.Snapshots
        );

    private static AuthResult AuthResult()
    {
        var characters = new CharacterSummary[8];
        characters[0] = new CharacterSummary(
            Local.Value,
            "Hero",
            Guid.Parse("77777777-7777-7777-7777-777777777777"),
            1
        );
        for (var index = 1; index < characters.Length; index++)
        {
            characters[index] = new CharacterSummary(Guid.Empty, string.Empty, Guid.Empty, 0);
        }

        return new AuthResult(Guid.Parse("33333333-3333-3333-3333-333333333333"), [.. characters], 0);
    }

    private sealed class FixtureLoader(ContentCache cache) : IContentSnapshotLoader
    {
        private readonly byte[] _bundle = "client-content-fixture"u8.ToArray();

        public Task<ContentSnapshotLoadResult> LoadAsync(ContentRevision revision, CancellationToken ct = default)
        {
            var hash = ContentHash.From(_bundle);
            Assert.True(cache.Store(revision, hash, _bundle).Success);
            return Task.FromResult(ContentSnapshotLoadResult.Ok(ClientContentFixture.Snapshot(), hash));
        }
    }
}
