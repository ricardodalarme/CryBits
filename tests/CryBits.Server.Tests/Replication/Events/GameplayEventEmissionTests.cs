using System.Buffers;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Errors;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Server.Replication.Events;
using CryBits.Server.Replication.Snapshots;
using CryBits.Server.Sessions;
using CryBits.Testing;

#pragma warning disable xUnit1051 // Every send in these tests is synchronous and in-memory; there is no cancellation to observe.

namespace CryBits.Server.Tests.Replication.Events;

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

        Assert.True(
            await emitter.EmitModuleAsync(ModuleFrames.Event(new LevelUpEvent(harness.LocalPlayer, 2, new Tick(1))))
        );
        await frames.SendProtocolErrorAsync(ProtocolErrorCode.BadFrame, "test");

        Assert.Equal(2, transport.Sent.Count);
        Assert.All(transport.Sent, sent => Assert.Equal(ChannelKind.Control, sent.Channel));

        var first = ReadSequence(transport.Sent[0].Payload);
        var second = ReadSequence(transport.Sent[1].Payload);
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

        var request = EncodeKeyframeRequest(0);
        var response = harness.Builder.BuildKeyframeResponse(harness.Observer, request);
        Assert.True(response.Success);

        await sender.SendKeyframeResponseAsync(response);

        var frame = Assert.Single(frames.Sent);
        Assert.Equal(MessageIds.KeyframeResponse, frame.MessageId);
        Assert.Equal(MessageChannel.Bulk, frame.Channel);
    }

    [Fact]
    public async Task AFailedKeyframeResponseBecomesAProtocolError()
    {
        var frames = new RecordingFrames();
        var sender = new SnapshotSender(frames, new RecordingTransport());

        await sender.SendKeyframeResponseAsync(
            KeyframeResponseResult.Fail(KeyframeResponseErrorCode.ZoneMismatch, "wrong zone")
        );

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

        var result = harness.Tick();
        Assert.True(await sender.SendAsync(result));

        var sent = Assert.Single(transport.Sent);
        Assert.Equal(ChannelKind.Snapshots, sent.Channel);
        Assert.Equal(DeliveryMode.ReliableOrdered, sent.Delivery);
        Assert.Equal(result.Payload.ToArray(), sent.Payload);
    }

    [Fact]
    public async Task ASkippedSnapshotSendsNothing()
    {
        var transport = new RecordingTransport();
        var sender = new SnapshotSender(new RecordingFrames(), transport);

        SnapshotBuildResult skipped = default;
        Assert.False(await sender.SendAsync(skipped));
        Assert.Empty(transport.Sent);
    }

    private static uint ReadSequence(byte[] framed)
    {
        var frame = FrameCodec.Read(new ReadOnlySequence<byte>(framed));
        Assert.True(frame.Success);
        return frame.Header.Sequence;
    }

    private static byte[] EncodeKeyframeRequest(uint lastSequence)
    {
        var buffer = new ArrayBufferWriter<byte>();
        Assert.True(
            MessageRegistry.TryWrite(
                MessageIds.KeyframeRequest,
                new KeyframeRequest(ReplicationTestKit.ZoneId.Value, lastSequence),
                buffer
            )
        );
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
            CancellationToken cancellationToken = default
        )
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
            CancellationToken cancellationToken = default
        )
        {
            Sent.Add(new Frame(messageId, channel, payload.ToArray()));
            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(SessionCloseReason reason, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;

        internal readonly record struct Frame(ushort MessageId, MessageChannel Channel, byte[] Payload);
    }
}
