using System.Buffers;
using System.Buffers.Binary;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Networking.Snapshots;
using static CryBits.Networking.Tests.Snapshots.SnapshotTestData;
using KeyframeRequest = CryBits.Networking.Snapshots.KeyframeRequest;
using KeyframeResponse = CryBits.Networking.Snapshots.KeyframeResponse;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>Keyframe request, response, baseline, and channel behavior.</summary>
public sealed class KeyframeProtocolTests
{
    [Fact]
    public void Request_RoundTrips()
    {
        var request = new KeyframeRequest(Zone, 42);

        byte[] encoded = EncodeRequest(request);
        KeyframeRequestReadResult result = KeyframeCodec.ReadRequest(new ReadOnlySequence<byte>(encoded));

        Assert.True(result.Success);
        Assert.Equal(request, result.Request);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Response_RoundTrips()
    {
        byte[] payload = Encode(Header(sequence: 30, baseline: 0, flags: SnapshotFlags.Keyframe));
        var response = new KeyframeResponse(Zone, 30, payload);

        byte[] encoded = EncodeResponse(response);
        KeyframeResponseReadResult result = KeyframeCodec.ReadResponse(new ReadOnlySequence<byte>(encoded));

        Assert.True(result.Success);
        Assert.Equal(Zone, result.Response.Zone);
        Assert.Equal(30u, result.Response.SnapshotSequence);
        Assert.Equal(payload, result.Response.Payload.ToArray());
    }

    [Fact]
    public void Request_RejectsTruncatedAndTrailingBytes()
    {
        byte[] encoded = EncodeRequest(new KeyframeRequest(Zone, 7));

        KeyframeRequestReadResult truncated = KeyframeCodec.ReadRequest(
            new ReadOnlySequence<byte>(encoded.AsSpan(0, KeyframeCodec.RequestSize - 1).ToArray()));
        byte[] trailingBytes = [.. encoded, 0];
        KeyframeRequestReadResult trailing = KeyframeCodec.ReadRequest(
            new ReadOnlySequence<byte>(trailingBytes));

        Assert.False(truncated.Success);
        Assert.Equal(SnapshotErrorCode.TruncatedPayload, truncated.Error?.Code);
        Assert.False(trailing.Success);
        Assert.Equal(SnapshotErrorCode.TrailingBytes, trailing.Error?.Code);
    }

    [Fact]
    public void Response_RejectsTruncatedAndTrailingBytes()
    {
        byte[] encoded = EncodeResponse(new KeyframeResponse(Zone, 3, Encode(Header())));
        byte[] trailingBytes = [.. encoded, 0];

        KeyframeResponseReadResult truncated = KeyframeCodec.ReadResponse(
            new ReadOnlySequence<byte>(encoded.AsSpan(0, encoded.Length - 1).ToArray()));
        KeyframeResponseReadResult trailing = KeyframeCodec.ReadResponse(
            new ReadOnlySequence<byte>(trailingBytes));

        Assert.False(truncated.Success);
        Assert.Equal(SnapshotErrorCode.TruncatedPayload, truncated.Error?.Code);
        Assert.False(trailing.Success);
        Assert.Equal(SnapshotErrorCode.TrailingBytes, trailing.Error?.Code);
    }

    [Fact]
    public void Response_RejectsOversizePayloadWithoutAllocating()
    {
        var writer = new ArrayBufferWriter<byte>();
        Span<byte> header = writer.GetSpan(KeyframeCodec.ResponseHeaderSize);
        Zone.Value.TryWriteBytes(header.Slice(0, 16));
        BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(16), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(20), KeyframeCodec.MaxKeyframeBytes + 1u);
        writer.Advance(KeyframeCodec.ResponseHeaderSize);

        KeyframeResponseReadResult result = KeyframeCodec.ReadResponse(
            new ReadOnlySequence<byte>(writer.WrittenSpan.ToArray()));

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.OversizeKeyframe, result.Error?.Code);
    }

    [Fact]
    public void Response_WriteRejectsOversizePayload()
    {
        var writer = new ArrayBufferWriter<byte>();
        var response = new KeyframeResponse(Zone, 1, new byte[KeyframeCodec.MaxKeyframeBytes + 1]);

        Assert.Throws<ArgumentException>(() => KeyframeCodec.WriteResponse(writer, response));
    }

    [Fact]
    public void FirstDelta_RequiresKeyframe()
    {
        var tracker = new SnapshotBaselineTracker();

        SnapshotApplyResult result = tracker.Apply(Header(sequence: 1, baseline: 0));

        Assert.True(result.RequiresKeyframe);
        Assert.False(tracker.HasBaseline);
    }

    [Fact]
    public void MatchingBaseline_AppliesAndAdvances()
    {
        var tracker = new SnapshotBaselineTracker(5);

        SnapshotApplyResult result = tracker.Apply(Header(sequence: 6, baseline: 5));

        Assert.Equal(SnapshotApplyStatus.Applied, result.Status);
        Assert.Equal(6u, tracker.Baseline);
    }

    [Fact]
    public void BaselineGap_RequiresKeyframe()
    {
        var tracker = new SnapshotBaselineTracker(5);

        SnapshotApplyResult result = tracker.Apply(Header(sequence: 9, baseline: 7));

        Assert.True(result.RequiresKeyframe);
        Assert.Equal(5u, tracker.Baseline);
    }

    [Fact]
    public void OlderBaseline_Applies()
    {
        var tracker = new SnapshotBaselineTracker(5);

        SnapshotApplyResult result = tracker.Apply(Header(sequence: 9, baseline: 3));

        Assert.False(result.RequiresKeyframe);
        Assert.Equal(9u, tracker.Baseline);
    }

    [Fact]
    public void OldSnapshot_IsSuperseded()
    {
        var tracker = new SnapshotBaselineTracker(5);

        SnapshotApplyResult result = tracker.Apply(Header(sequence: 5, baseline: 5));

        Assert.True(result.Superseded);
        Assert.Equal(5u, tracker.Baseline);
    }

    [Fact]
    public void Keyframe_ResetsBaseline()
    {
        var tracker = new SnapshotBaselineTracker(5);

        SnapshotApplyResult keyframe = tracker.Apply(
            Header(sequence: 20, baseline: 0, flags: SnapshotFlags.Keyframe));
        Assert.True(keyframe.Applied);
        Assert.Equal(20u, tracker.Baseline);

        SnapshotApplyResult delta = tracker.Apply(Header(sequence: 21, baseline: 20));

        Assert.True(delta.Applied);
        Assert.Equal(21u, tracker.Baseline);
    }

    [Fact]
    public void KeyframeOlderThanBaseline_IsSuperseded()
    {
        var tracker = new SnapshotBaselineTracker(20);

        SnapshotApplyResult result = tracker.ApplyKeyframe(19);

        Assert.True(result.Superseded);
        Assert.Equal(20u, tracker.Baseline);
    }

    [Fact]
    public void KeyframeZero_IsSuperseded()
    {
        var tracker = new SnapshotBaselineTracker();

        SnapshotApplyResult result = tracker.ApplyKeyframe(0);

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
        KeyframeDecision decision = KeyframePolicy.Decide(
            new KeyframeRequest(Zone, 0),
            journalFloorSequence: 10,
            currentSnapshotSequence: 50);

        Assert.True(decision.SendKeyframe);
        Assert.Equal(0u, decision.BaselineSequence);
    }

    [Fact]
    public void Policy_RequestsKeyframeWhenBaselineLeftTheJournal()
    {
        KeyframeDecision decision = KeyframePolicy.Decide(
            new KeyframeRequest(Zone, 9),
            journalFloorSequence: 10,
            currentSnapshotSequence: 50);

        Assert.True(decision.SendKeyframe);
    }

    [Fact]
    public void Policy_RequestsKeyframeForFutureSequence()
    {
        KeyframeDecision decision = KeyframePolicy.Decide(
            new KeyframeRequest(Zone, 51),
            journalFloorSequence: 10,
            currentSnapshotSequence: 50);

        Assert.True(decision.SendKeyframe);
    }

    [Theory]
    [InlineData(10, 20u)]
    [InlineData(10, 50u)]
    [InlineData(0, 50u)]
    public void Policy_SendsDeltaWhenBaselineIsCovered(uint floor, uint last)
    {
        KeyframeDecision decision = KeyframePolicy.Decide(
            new KeyframeRequest(Zone, last),
            floor,
            currentSnapshotSequence: 50);

        Assert.False(decision.SendKeyframe);
        Assert.Equal(last, decision.BaselineSequence);
    }

    [Fact]
    public void BaselineGap_EndToEnd_KeyframeResetsClient()
    {
        var tracker = new SnapshotBaselineTracker(3);
        var request = new KeyframeRequest(Zone, tracker.Baseline);

        KeyframeDecision decision = KeyframePolicy.Decide(request, journalFloorSequence: 10, currentSnapshotSequence: 40);
        byte[] keyframePayload = Encode(Header(sequence: 41, baseline: 0, flags: SnapshotFlags.Keyframe));
        var response = new KeyframeResponse(Zone, 41, keyframePayload);

        KeyframeResponseReadResult decoded = KeyframeCodec.ReadResponse(
            new ReadOnlySequence<byte>(EncodeResponse(response)));
        SnapshotReadResult snapshot = Decode(decoded.Response.Payload.Span);
        SnapshotApplyResult applied = tracker.Apply(snapshot.Header);

        Assert.True(decision.SendKeyframe);
        Assert.True(decoded.Success);
        Assert.True(snapshot.Success);
        Assert.True(applied.Applied);
        Assert.Equal(41u, tracker.Baseline);
    }

    [Fact]
    public void Channels_UseTheSchemaTableAndDocumentedFallbacks()
    {
        Assert.Equal(MessageChannel.Control, SnapshotChannels.KeyframeRequest);
        Assert.Equal(MessageChannel.Bulk, SnapshotChannels.KeyframeResponse);
        Assert.Equal(MessageChannel.Control, MessageChannels.Of(MessageIds.ClientHello));
        Assert.Equal(
            MessageChannel.Control,
            SnapshotChannels.Resolve(MessageIds.ClientHello, MessageChannel.Bulk));
    }

    [Fact]
    public void Response_ReadsAMultiSegmentPayload()
    {
        byte[] payload = Encode(Header(sequence: 30, baseline: 0, flags: SnapshotFlags.Keyframe));
        byte[] encoded = EncodeResponse(new KeyframeResponse(Zone, 30, payload));

        for (int split = 1; split < encoded.Length; split++)
        {
            KeyframeResponseReadResult result = KeyframeCodec.ReadResponse(MultiSegment(encoded, split));

            Assert.True(result.Success, "split at " + split);
            Assert.Equal(Zone, result.Response.Zone);
            Assert.Equal(30u, result.Response.SnapshotSequence);
            Assert.Equal(payload, result.Response.Payload.ToArray());
        }
    }

    [Fact]
    public void Response_RejectsAnOversizeEncodedPayloadBeforeCopying()
    {
        int length = KeyframeCodec.ResponseHeaderSize + KeyframeCodec.MaxKeyframeBytes + 1;
        var buffer = new byte[length];
        Zone.Value.TryWriteBytes(buffer.AsSpan(0, 16));
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(20), (uint)KeyframeCodec.MaxKeyframeBytes);
        ReadOnlySequence<byte> encoded = MultiSegment(buffer, 16);

        _ = KeyframeCodec.ReadResponse(encoded);
        long before = GC.GetAllocatedBytesForCurrentThread();
        KeyframeResponseReadResult result = KeyframeCodec.ReadResponse(encoded);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.OversizeKeyframe, result.Error?.Code);
        Assert.True(
            allocated < 256 * 1024,
            "The decoder allocated " + allocated + " byte(s) before rejecting an oversize response.");
    }

    [Fact]
    public void MaxKeyframeBytes_LeavesRoomForTheResponseHeaderInOneReliableFrame()
    {
        Assert.Equal(FrameCodec.MaxPayloadLength - KeyframeCodec.ResponseHeaderSize, KeyframeCodec.MaxKeyframeBytes);
        Assert.True(KeyframeCodec.ResponseHeaderSize + KeyframeCodec.MaxKeyframeBytes <= FrameCodec.MaxPayloadLength);
    }

    [Fact]
    public void StaleDeltaWithWrongBaseline_IsSuperseded()
    {
        var tracker = new SnapshotBaselineTracker(5);

        SnapshotApplyResult result = tracker.Apply(Header(sequence: 4, baseline: 3));

        Assert.True(result.Superseded);
        Assert.False(result.RequiresKeyframe);
        Assert.Equal(5u, tracker.Baseline);
    }

    [Fact]
    public void DuplicateDeltaWithWrongBaseline_IsSuperseded()
    {
        var tracker = new SnapshotBaselineTracker(5);

        SnapshotApplyResult result = tracker.Apply(Header(sequence: 5, baseline: 99));

        Assert.True(result.Superseded);
        Assert.Equal(5u, tracker.Baseline);
    }

    [Fact]
    public void Policy_WithNoJournalFloor_SendsDeltaForAnOlderBaseline()
    {
        KeyframeDecision decision = KeyframePolicy.Decide(
            new KeyframeRequest(Zone, 20),
            journalFloorSequence: 0,
            currentSnapshotSequence: 50);

        Assert.False(decision.SendKeyframe);
        Assert.Equal(20u, decision.BaselineSequence);
    }

    [Fact]
    public void KeyframeMessageIds_AreReservedWithDocumentedUndeclaredGap()
    {
        // Ids 9 and 10 are reserved by this package. W7-F owns the schema
        // declaration in MessageRegistry; until it lands MessageChannels.TryGet
        // rejects the ids and the channel resolver falls back. Both states are
        // legal for W5-D, so this test asserts the reservation and the resolver
        // contract instead of hard-failing when W7-F declares the messages.
        Assert.Equal(9, SnapshotChannels.KeyframeRequestMessageId);
        Assert.Equal(10, SnapshotChannels.KeyframeResponseMessageId);
        Assert.NotEqual(
            SnapshotChannels.KeyframeRequestMessageId,
            SnapshotChannels.KeyframeResponseMessageId);

        bool requestDeclared = MessageChannels.TryGet(
            SnapshotChannels.KeyframeRequestMessageId,
            out MessageChannel requestChannel);
        bool responseDeclared = MessageChannels.TryGet(
            SnapshotChannels.KeyframeResponseMessageId,
            out MessageChannel responseChannel);

        Assert.Equal(
            requestDeclared ? requestChannel : MessageChannel.Control,
            SnapshotChannels.KeyframeRequest);
        Assert.Equal(
            responseDeclared ? responseChannel : MessageChannel.Bulk,
            SnapshotChannels.KeyframeResponse);
    }

    private static byte[] EncodeRequest(in KeyframeRequest request)
    {
        var writer = new ArrayBufferWriter<byte>();
        KeyframeCodec.WriteRequest(writer, request);
        return writer.WrittenSpan.ToArray();
    }

    private static byte[] EncodeResponse(in KeyframeResponse response)
    {
        var writer = new ArrayBufferWriter<byte>();
        KeyframeCodec.WriteResponse(writer, response);
        return writer.WrittenSpan.ToArray();
    }
}
