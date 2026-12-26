using CryBits.Content.Definitions;
using CryBits.Contracts.Common;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Death;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Spawning;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Replication;
using CryBits.Server.Sessions;
using CryBits.Testing;
using System.Buffers;

#pragma warning disable xUnit1051 // Every send in these tests is synchronous and in-memory; there is no cancellation to observe.

namespace CryBits.Server.Tests.Replication;

/// <summary>
/// Covers the server half of ADR-056: typed W3-B events become generated payloads framed by
/// <see cref="ISessionFrames"/>, which owns the only per-channel sequence counter.
/// </summary>
[Collection(ReplicationCollection.Name)]
public sealed class GameplayEventEmissionTests
{
    [Fact]
    public async Task SessionFramesIsTheOnlySequenceAuthority()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        var transport = new RecordingTransport();
        var frames = new SessionFrames(transport);
        var emitter = new GameplayEventEmitter(frames);

        Assert.True(await emitter.EmitModuleAsync(ModuleFrames.Event(new LevelUpEvent(harness.LocalPlayer, 2, new Tick(1)))));
        await frames.SendProtocolErrorAsync(ProtocolErrorCode.BadFrame, "test");

        Assert.Equal(2, transport.Sent.Count);
        Assert.All(transport.Sent, sent => Assert.Equal(ChannelKind.Control, sent.Channel));

        uint first = ReadSequence(transport.Sent[0].Payload);
        uint second = ReadSequence(transport.Sent[1].Payload);
        Assert.True(second > first);
        Assert.Equal(0u, first);
        Assert.Equal(1u, second);
    }

    [Fact]
    public async Task TheKeyframeResponseRidesTheBulkChannelWithIdTen()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        var frames = new RecordingFrames();
        var sender = new SnapshotSender(frames, new RecordingTransport());

        byte[] request = EncodeKeyframeRequest(0);
        KeyframeResponseResult response = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        Assert.True(response.Success);

        await sender.SendKeyframeResponseAsync(response);

        RecordingFrames.Frame frame = Assert.Single(frames.Sent);
        Assert.Equal(MessageIds.KeyframeResponse, frame.MessageId);
        Assert.Equal(MessageChannel.Bulk, frame.Channel);
    }

    [Fact]
    public async Task AFailedKeyframeResponseBecomesAProtocolError()
    {
        var harness = new ReplicationHarness();
        var frames = new RecordingFrames();
        var sender = new SnapshotSender(frames, new RecordingTransport());

        await sender.SendKeyframeResponseAsync(KeyframeResponseResult.Fail(
            KeyframeResponseErrorCode.ZoneMismatch,
            "wrong zone"));

        Assert.Empty(frames.Sent);
        Assert.Single(frames.ProtocolErrors);
        Assert.Equal(ProtocolErrorCode.InvalidState, frames.ProtocolErrors[0].Code);
    }

    [Fact]
    public async Task ASnapshotIsSentAsOneUnframedSnapshotPayload()
    {
        var harness = new ReplicationHarness();
        var transport = new RecordingTransport();
        var sender = new SnapshotSender(new RecordingFrames(), transport);

        SnapshotBuildResult result = harness.Tick();
        Assert.True(await sender.SendAsync(result));

        var sent = Assert.Single(transport.Sent);
        Assert.Equal(ChannelKind.Snapshots, sent.Channel);
        Assert.Equal(DeliveryMode.ReliableOrdered, sent.Delivery);
        Assert.Equal(result.Payload.ToArray(), sent.Payload);
    }

    [Fact]
    public async Task ASkippedSnapshotSendsNothing()
    {
        var harness = new ReplicationHarness();
        var transport = new RecordingTransport();
        var sender = new SnapshotSender(new RecordingFrames(), transport);

        SnapshotBuildResult skipped = default;
        Assert.False(await sender.SendAsync(skipped));
        Assert.Empty(transport.Sent);
    }

    private static void AssertNumericParity<TContract, TWire>()
        where TContract : struct, Enum
        where TWire : struct, Enum
    {
        TContract[] contract = Enum.GetValues<TContract>();
        TWire[] wire = Enum.GetValues<TWire>();

        Assert.Equal(contract.Length, wire.Length);

        foreach (TContract value in contract)
        {
            int numeric = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
            var copy = (TWire)Enum.ToObject(typeof(TWire), numeric);

            Assert.True(Enum.IsDefined(copy), typeof(TWire).Name + " is missing " + value + " (" + numeric + ").");
            Assert.Equal(value.ToString(), copy.ToString());
        }
    }

    private static uint ReadSequence(byte[] framed)
    {
        FrameReadResult frame = FrameCodec.Read(new ReadOnlySequence<byte>(framed));
        Assert.True(frame.Success);
        return frame.Header.Sequence;
    }

    private static byte[] EncodeKeyframeRequest(uint lastSequence)
    {
        var buffer = new ArrayBufferWriter<byte>();
        Assert.True(MessageRegistry.TryWrite(
            MessageIds.KeyframeRequest,
            new CryBits.Networking.Messages.KeyframeRequest(ReplicationTestKit.ZoneId.Value, lastSequence),
            buffer));
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Records framed calls without owning a sequence counter.</summary>
    private sealed class RecordingFrames : ISessionFrames
    {
        public List<Frame> Sent { get; } = [];

        public List<(ProtocolErrorCode Code, string Detail)> ProtocolErrors { get; } = [];

        public ValueTask SendProtocolErrorAsync(
            ProtocolErrorCode code,
            string detail,
            CancellationToken cancellationToken = default)
        {
            ProtocolErrors.Add((code, detail));
            return ValueTask.CompletedTask;
        }

        public ValueTask SendAuthResultRefusalAsync(ushort errorCode, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        public ValueTask SendAsync(
            ushort messageId,
            MessageChannel channel,
            ReadOnlyMemory<byte> payload,
            CancellationToken cancellationToken = default)
        {
            Sent.Add(new Frame(messageId, channel, payload.ToArray()));
            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(SessionCloseReason reason, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        internal readonly record struct Frame(ushort MessageId, MessageChannel Channel, byte[] Payload);
    }
}
