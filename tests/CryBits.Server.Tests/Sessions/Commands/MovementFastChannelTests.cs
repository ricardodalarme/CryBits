using System.Buffers;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Movement;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Messages;
using CryBits.Server.Sessions;
using CryBits.Server.Tests.Integration;

namespace CryBits.Server.Tests.Sessions.Commands;

/// <summary>MovementState bundles on the fast channel: redundancy, dedupe and one input per tick.</summary>
public sealed class MovementFastChannelTests
{
    [Fact]
    public async Task Redundant_movement_bundle_applies_one_input_per_tick_and_ignores_processed_sequences()
    {
        using var harness = new RuntimeHarness(systems: [new MovementSystem()]);
        var player = harness.SpawnPlayer(10, 10);
        var session = await harness.JoinAsync();
        harness.Tick();
        Assert.True(harness.Interest.TryGetObserver(session.Id, out var observer));
        var alias = observer.LocalPlayer.Value;

        var playerKey = harness.Zone.World.Entities.Key(player);
        Assert.NotEqual(EntityKey.Empty, playerKey);
        var start = harness.Zone.World.Read<Position>(player).World;

        // One packet carries two unconfirmed inputs: right, then down.
        var firstBundle = Bundle(alias, (1, Heading.Right, MovementMode.Walk), (2, Heading.Down, MovementMode.Walk));
        Assert.True(harness.QueueCommand(session, firstBundle, 1, ChannelKind.Movement));

        var firstTick = harness.Tick();
        Assert.Equal(1, firstTick.CommandsAccepted);
        Assert.Equal(0, firstTick.CommandsRejected);
        var afterFirst = harness.Zone.World.Read<Position>(player).World;
        Assert.True(afterFirst.X > start.X, "the first tick must apply the first movement input");
        Assert.Equal(start.Y, afterFirst.Y);

        // The second bundled input waits for the next tick: at most one input per tick.
        var secondTick = harness.Tick();
        Assert.Equal(0, secondTick.CommandsRejected);
        var afterSecond = harness.Zone.World.Read<Position>(player).World;
        Assert.Equal(afterFirst.X, afterSecond.X);
        Assert.True(afterSecond.Y > afterFirst.Y, "the second input must apply on the next tick");

        // Replaying the same bundle is ignored: no rejection, no extra command.
        Assert.True(harness.QueueCommand(session, firstBundle, 2, ChannelKind.Movement));
        var duplicateTick = harness.Tick();
        Assert.Equal(0, duplicateTick.CommandsAccepted);
        Assert.Equal(0, duplicateTick.CommandsRejected);
        Assert.Equal(SessionState.Active, session.Actor.State);

        // A bundle with an old duplicate and a new input accepts only the new one.
        var beforeLeft = harness.Zone.World.Read<Position>(player).World;
        var mixedBundle = Bundle(alias, (2, Heading.Down, MovementMode.Walk), (3, Heading.Left, MovementMode.Walk));
        Assert.True(harness.QueueCommand(session, mixedBundle, 3, ChannelKind.Movement));
        var mixedTick = harness.Tick();
        Assert.Equal(1, mixedTick.CommandsAccepted);
        Assert.Equal(0, mixedTick.CommandsRejected);
        var afterLeft = harness.Zone.World.Read<Position>(player).World;
        Assert.True(afterLeft.X < beforeLeft.X, "the fresh input must apply");
        Assert.Equal(beforeLeft.Y, afterLeft.Y);
    }

    [Fact]
    public async Task A_flood_of_movement_inputs_never_moves_faster_than_one_step_per_tick()
    {
        using var harness = new RuntimeHarness(systems: [new MovementSystem()]);
        var player = harness.SpawnPlayer(10, 10);
        var session = await harness.JoinAsync();
        harness.Tick();
        Assert.True(harness.Interest.TryGetObserver(session.Id, out var observer));
        var alias = observer.LocalPlayer.Value;
        var speed = harness.Content.Rules.Movement.WalkUnitsPerTick;
        uint sequence = 0;

        for (var round = 0; round < 12; round++)
        {
            var frames = new List<(uint Sequence, Heading Heading, MovementMode Mode)>();
            for (var index = 0; index < 4; index++)
            {
                sequence++;
                frames.Add((sequence, Heading.Right, MovementMode.Walk));
            }

            Assert.True(harness.QueueCommand(session, Bundle(alias, [.. frames]), sequence, ChannelKind.Movement));
            var before = harness.Zone.World.Read<Position>(player).World;
            var result = harness.Tick();
            var after = harness.Zone.World.Read<Position>(player).World;

            Assert.InRange(after.X - before.X, 0, speed);
            Assert.Equal(before.Y, after.Y);
            Assert.Equal(SessionState.Active, session.Actor.State);
        }
    }

    [Fact]
    public async Task A_message_with_more_than_four_movement_inputs_is_refused()
    {
        using var harness = new RuntimeHarness(systems: [new MovementSystem()]);
        harness.SpawnPlayer(10, 10);
        var session = await harness.JoinAsync();
        harness.Tick();
        Assert.True(harness.Interest.TryGetObserver(session.Id, out var observer));
        var alias = observer.LocalPlayer.Value;
        var bundle = Bundle(
            alias,
            [.. Enumerable.Range(1, 5).Select(static n => ((uint)n, Heading.Right, MovementMode.Walk))]
        );

        Assert.True(harness.QueueCommand(session, bundle, 1, ChannelKind.Movement));
        var result = harness.Tick();

        Assert.Equal(1, result.CommandsRejected);
    }

    private static byte[] Bundle(uint alias, params (uint Sequence, Heading Heading, MovementMode Mode)[] moves)
    {
        var buffer = new ArrayBufferWriter<byte>(moves.Length * 32);
        foreach ((var sequence, var heading, var mode) in moves)
        {
            var frame = RuntimeHarness.FrameCommand(
                MessageIds.Move,
                new Move(alias, sequence, heading.Value, mode),
                sequence
            );
            frame.Span.CopyTo(buffer.GetSpan(frame.Length));
            buffer.Advance(frame.Length);
        }

        return buffer.WrittenSpan.ToArray();
    }
}
