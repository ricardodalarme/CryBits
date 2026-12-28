using System.Buffers;
using System.Buffers.Binary;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using static CryBits.Networking.Tests.Snapshots.SnapshotTestData;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>Keyframe request, response, baseline, and channel behavior.</summary>
public sealed class KeyframeProtocolTests
{
    [Fact]
    public void Request_RoundTrips()
    {
        var request = new KeyframeRequestData(Zone, 42);

        var encoded = EncodeRequest(request);

        Assert.True(MessageRegistry.TryRead(MessageIds.KeyframeRequest, encoded, out var message));
        var decoded = Assert.IsType<KeyframeRequest>(message);
        Assert.Equal(Zone.Value, decoded.ZoneId);
        Assert.Equal(42u, decoded.LastSnapshotSequence);
    }

    [Fact]
    public void Response_RoundTrips()
    {
        var payload = Encode(Header(sequence: 30, baseline: 0, flags: SnapshotFlags.Keyframe));
        var response = new KeyframeResponseData(Zone, 30, payload);

        var encoded = EncodeResponse(response);

        Assert.True(KeyframeFrame.TryDecode(encoded, out var decoded));
        Assert.Equal(Zone.Value, decoded.ZoneId);
        Assert.Equal(30u, decoded.SnapshotSequence);
        Assert.Equal(payload, decoded.Payload.ToArray());
    }

    [Fact]
    public void Request_RejectsTruncatedAndTrailingBytes()
    {
        var encoded = EncodeRequest(new KeyframeRequestData(Zone, 7));
        byte[] trailingBytes = [.. encoded, 0];

        Assert.False(MessageRegistry.TryRead(MessageIds.KeyframeRequest, encoded.AsSpan(0, encoded.Length - 1), out _));
        Assert.False(MessageRegistry.TryRead(MessageIds.KeyframeRequest, trailingBytes, out _));
    }

    [Fact]
    public void Response_RejectsTruncatedAndTrailingBytes()
    {
        var encoded = EncodeResponse(new KeyframeResponseData(Zone, 3, Encode(Header())));
        byte[] trailingBytes = [.. encoded, 0];

        Assert.False(KeyframeFrame.TryDecode(encoded.AsSpan(0, encoded.Length - 1), out _));
        Assert.False(KeyframeFrame.TryDecode(trailingBytes, out _));
    }

    [Fact]
    public void Response_RejectsOversizePayloadWithoutAllocating()
    {
        var writer = new ArrayBufferWriter<byte>();
        var header = writer.GetSpan(KeyframeFrame.ResponseHeaderSize);
        Zone.Value.TryWriteBytes(header[..16]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[20..], KeyframeFrame.MaxKeyframeBytes + 1u);
        writer.Advance(KeyframeFrame.ResponseHeaderSize);

        Assert.False(KeyframeFrame.TryDecode(writer.WrittenSpan, out _));
    }

    [Fact]
    public void Response_WriteRejectsOversizePayload()
    {
        var response = new KeyframeResponse(Zone.Value, 1, new byte[KeyframeFrame.MaxKeyframeBytes + 1]);

        Assert.False(KeyframeFrame.TryEncode(response, out _));
    }

    [Fact]
    public void FirstDelta_RequiresKeyframe()
    {
        var tracker = new SnapshotBaselineTracker();

        var result = tracker.Apply(Header(sequence: 1, baseline: 0));

        Assert.True(result.RequiresKeyframe);
        Assert.False(tracker.HasBaseline);
    }

    [Fact]
    public void MatchingBaseline_AppliesAndAdvances()
    {
        var tracker = new SnapshotBaselineTracker(5);

        var result = tracker.Apply(Header(sequence: 6, baseline: 5));

        Assert.Equal(SnapshotApplyStatus.Applied, result.Status);
        Assert.Equal(6u, tracker.Baseline);
    }

    [Fact]
    public void BaselineGap_RequiresKeyframe()
    {
        var tracker = new SnapshotBaselineTracker(5);

        var result = tracker.Apply(Header(sequence: 9, baseline: 7));

        Assert.True(result.RequiresKeyframe);
        Assert.Equal(5u, tracker.Baseline);
    }

    [Fact]
    public void OlderBaseline_Applies()
    {
        var tracker = new SnapshotBaselineTracker(5);

        var result = tracker.Apply(Header(sequence: 9, baseline: 3));

        Assert.False(result.RequiresKeyframe);
        Assert.Equal(9u, tracker.Baseline);
    }

    [Fact]
    public void OldSnapshot_IsSuperseded()
    {
        var tracker = new SnapshotBaselineTracker(5);

        var result = tracker.Apply(Header(sequence: 5, baseline: 5));

        Assert.True(result.Superseded);
        Assert.Equal(5u, tracker.Baseline);
    }

    [Fact]
    public void Keyframe_ResetsBaseline()
    {
        var tracker = new SnapshotBaselineTracker(5);

        var keyframe = tracker.Apply(Header(sequence: 20, baseline: 0, flags: SnapshotFlags.Keyframe));
        Assert.True(keyframe.Applied);
        Assert.Equal(20u, tracker.Baseline);

        var delta = tracker.Apply(Header(sequence: 21, baseline: 20));

        Assert.True(delta.Applied);
        Assert.Equal(21u, tracker.Baseline);
    }

    [Fact]
    public void KeyframeOlderThanBaseline_IsSuperseded()
    {
        var tracker = new SnapshotBaselineTracker(20);

        var result = tracker.ApplyKeyframe(19);

        Assert.True(result.Superseded);
        Assert.Equal(20u, tracker.Baseline);
    }

    [Fact]
    public void KeyframeZero_IsSuperseded()
    {
        var tracker = new SnapshotBaselineTracker();

        var result = tracker.ApplyKeyframe(0);

        Assert.True(result.Superseded);
        Assert.False(tracker.HasBaseline);
    }

    [Fact]
    public void Reset_RequiresAKeyframeForTheNextDelta()
    {
        var tracker = new SnapshotBaselineTracker(20);

        tracker.Reset();

        Assert.True(tracker.Apply(Header(sequence: 21, baseline: 20)).RequiresKeyframe);
    }

    [Fact]
    public void Policy_RequestsKeyframeForJoiningClient()
    {
        var decision = KeyframePolicy.Decide(
            new KeyframeRequestData(Zone, 0),
            journalFloorSequence: 10,
            currentSnapshotSequence: 50
        );

        Assert.True(decision.SendKeyframe);
        Assert.Equal(0u, decision.BaselineSequence);
    }

    [Fact]
    public void Policy_RequestsKeyframeWhenBaselineLeftTheJournal()
    {
        var decision = KeyframePolicy.Decide(
            new KeyframeRequestData(Zone, 9),
            journalFloorSequence: 10,
            currentSnapshotSequence: 50
        );

        Assert.True(decision.SendKeyframe);
    }

    [Fact]
    public void Policy_RequestsKeyframeForFutureSequence()
    {
        var decision = KeyframePolicy.Decide(
            new KeyframeRequestData(Zone, 51),
            journalFloorSequence: 10,
            currentSnapshotSequence: 50
        );

        Assert.True(decision.SendKeyframe);
    }

    [Theory]
    [InlineData(10, 20u)]
    [InlineData(10, 50u)]
    [InlineData(0, 50u)]
    public void Policy_SendsDeltaWhenBaselineIsCovered(uint floor, uint last)
    {
        var decision = KeyframePolicy.Decide(new KeyframeRequestData(Zone, last), floor, currentSnapshotSequence: 50);

        Assert.False(decision.SendKeyframe);
        Assert.Equal(last, decision.BaselineSequence);
    }

    [Fact]
    public void BaselineGap_EndToEnd_KeyframeResetsClient()
    {
        var tracker = new SnapshotBaselineTracker(3);
        var request = new KeyframeRequestData(Zone, tracker.Baseline);

        var decision = KeyframePolicy.Decide(request, journalFloorSequence: 10, currentSnapshotSequence: 40);
        var keyframePayload = Encode(Header(sequence: 41, baseline: 0, flags: SnapshotFlags.Keyframe));
        var response = new KeyframeResponseData(Zone, 41, keyframePayload);

        Assert.True(KeyframeFrame.TryDecode(EncodeResponse(response), out var decoded));
        var snapshot = Decode(decoded.Payload.Span);
        var applied = tracker.Apply(snapshot.Header);

        Assert.True(decision.SendKeyframe);
        Assert.True(snapshot.Success);
        Assert.True(applied.Applied);
        Assert.Equal(41u, tracker.Baseline);
    }

    [Fact]
    public void Channels_UseTheGeneratedTable()
    {
        Assert.True(MessageChannels.TryGet(MessageIds.KeyframeRequest, out var request));
        Assert.Equal(MessageChannel.Control, request);
        Assert.True(MessageChannels.TryGet(MessageIds.KeyframeResponse, out var response));
        Assert.Equal(MessageChannel.Bulk, response);
        Assert.Equal(MessageChannel.Control, MessageChannels.Of(MessageIds.ClientHello));
    }

    [Fact]
    public void Response_RejectsAnOversizeEncodedPayloadBeforeCopying()
    {
        var length = KeyframeFrame.ResponseHeaderSize + KeyframeFrame.MaxKeyframeBytes + 1;
        var buffer = new byte[length];
        Zone.Value.TryWriteBytes(buffer.AsSpan(0, 16));
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(20), KeyframeFrame.MaxKeyframeBytes);

        _ = KeyframeFrame.TryDecode(buffer, out _);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var accepted = KeyframeFrame.TryDecode(buffer, out _);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.False(accepted);
        Assert.True(
            allocated < 256 * 1024,
            "The decoder allocated " + allocated + " byte(s) before rejecting an oversize response."
        );
    }

    [Fact]
    public void MaxKeyframeBytes_LeavesRoomForTheResponseHeaderInOneReliableFrame()
    {
        Assert.Equal(FrameCodec.MaxPayloadLength - KeyframeFrame.ResponseHeaderSize, KeyframeFrame.MaxKeyframeBytes);
        Assert.True(KeyframeFrame.ResponseHeaderSize + KeyframeFrame.MaxKeyframeBytes <= FrameCodec.MaxPayloadLength);
    }

    [Fact]
    public void StaleDeltaWithWrongBaseline_IsSuperseded()
    {
        var tracker = new SnapshotBaselineTracker(5);

        var result = tracker.Apply(Header(sequence: 4, baseline: 3));

        Assert.True(result.Superseded);
        Assert.False(result.RequiresKeyframe);
        Assert.Equal(5u, tracker.Baseline);
    }

    [Fact]
    public void DuplicateDeltaWithWrongBaseline_IsSuperseded()
    {
        var tracker = new SnapshotBaselineTracker(5);

        var result = tracker.Apply(Header(sequence: 5, baseline: 99));

        Assert.True(result.Superseded);
        Assert.Equal(5u, tracker.Baseline);
    }

    [Fact]
    public void Policy_WithNoJournalFloor_SendsDeltaForAnOlderBaseline()
    {
        var decision = KeyframePolicy.Decide(
            new KeyframeRequestData(Zone, 20),
            journalFloorSequence: 0,
            currentSnapshotSequence: 50
        );

        Assert.False(decision.SendKeyframe);
        Assert.Equal(20u, decision.BaselineSequence);
    }

    [Fact]
    public void KeyframeMessageIds_AreDeclaredOnTheirChannels()
    {
        Assert.Equal(9, MessageIds.KeyframeRequest);
        Assert.Equal(10, MessageIds.KeyframeResponse);
        Assert.Equal(MessageChannel.Control, MessageChannels.Of(MessageIds.KeyframeRequest));
        Assert.Equal(MessageChannel.Bulk, MessageChannels.Of(MessageIds.KeyframeResponse));
    }

    private static byte[] EncodeRequest(in KeyframeRequestData request)
    {
        var writer = new ArrayBufferWriter<byte>();
        var message = new KeyframeRequest(request.Zone.Value, request.LastSnapshotSequence);
        Assert.True(MessageRegistry.TryWrite(MessageIds.KeyframeRequest, message, writer));
        return writer.WrittenSpan.ToArray();
    }

    private static byte[] EncodeResponse(in KeyframeResponseData response)
    {
        var writer = new ArrayBufferWriter<byte>();
        var message = new KeyframeResponse(response.Zone.Value, response.SnapshotSequence, response.Payload);
        Assert.True(MessageRegistry.TryWrite(MessageIds.KeyframeResponse, message, writer));
        return writer.WrittenSpan.ToArray();
    }
}
