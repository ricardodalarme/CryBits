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
        var result = KeyframeCodec.ReadRequest(new ReadOnlySequence<byte>(encoded));

        Assert.True(result.Success);
        Assert.Equal(request, result.Request);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Response_RoundTrips()
    {
        var payload = Encode(Header(sequence: 30, baseline: 0, flags: SnapshotFlags.Keyframe));
        var response = new KeyframeResponseData(Zone, 30, payload);

        var encoded = EncodeResponse(response);
        var result = KeyframeCodec.ReadResponse(new ReadOnlySequence<byte>(encoded));

        Assert.True(result.Success);
        Assert.Equal(Zone, result.Response.Zone);
        Assert.Equal(30u, result.Response.SnapshotSequence);
        Assert.Equal(payload, result.Response.Payload.ToArray());
    }

    [Fact]
    public void Request_RejectsTruncatedAndTrailingBytes()
    {
        var encoded = EncodeRequest(new KeyframeRequestData(Zone, 7));

        var truncated = KeyframeCodec.ReadRequest(
            new ReadOnlySequence<byte>(encoded.AsSpan(0, KeyframeCodec.RequestSize - 1).ToArray())
        );
        byte[] trailingBytes = [.. encoded, 0];
        var trailing = KeyframeCodec.ReadRequest(new ReadOnlySequence<byte>(trailingBytes));

        Assert.False(truncated.Success);
        Assert.Equal(SnapshotErrorCode.TruncatedPayload, truncated.Error?.Code);
        Assert.False(trailing.Success);
        Assert.Equal(SnapshotErrorCode.TrailingBytes, trailing.Error?.Code);
    }

    [Fact]
    public void Response_RejectsTruncatedAndTrailingBytes()
    {
        var encoded = EncodeResponse(new KeyframeResponseData(Zone, 3, Encode(Header())));
        byte[] trailingBytes = [.. encoded, 0];

        var truncated = KeyframeCodec.ReadResponse(
            new ReadOnlySequence<byte>(encoded.AsSpan(0, encoded.Length - 1).ToArray())
        );
        var trailing = KeyframeCodec.ReadResponse(new ReadOnlySequence<byte>(trailingBytes));

        Assert.False(truncated.Success);
        Assert.Equal(SnapshotErrorCode.TruncatedPayload, truncated.Error?.Code);
        Assert.False(trailing.Success);
        Assert.Equal(SnapshotErrorCode.TrailingBytes, trailing.Error?.Code);
    }

    [Fact]
    public void Response_RejectsOversizePayloadWithoutAllocating()
    {
        var writer = new ArrayBufferWriter<byte>();
        var header = writer.GetSpan(KeyframeCodec.ResponseHeaderSize);
        Zone.Value.TryWriteBytes(header[..16]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[20..], KeyframeCodec.MaxKeyframeBytes + 1u);
        writer.Advance(KeyframeCodec.ResponseHeaderSize);

        var result = KeyframeCodec.ReadResponse(new ReadOnlySequence<byte>(writer.WrittenSpan.ToArray()));

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.OversizeKeyframe, result.Error?.Code);
    }

    [Fact]
    public void Response_WriteRejectsOversizePayload()
    {
        var writer = new ArrayBufferWriter<byte>();
        var response = new KeyframeResponseData(Zone, 1, new byte[KeyframeCodec.MaxKeyframeBytes + 1]);

        Assert.Throws<ArgumentException>(() => KeyframeCodec.WriteResponse(writer, response));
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

        var decoded = KeyframeCodec.ReadResponse(new ReadOnlySequence<byte>(EncodeResponse(response)));
        var snapshot = Decode(decoded.Response.Payload.Span);
        var applied = tracker.Apply(snapshot.Header);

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
        Assert.Equal(MessageChannel.Control, SnapshotChannels.Resolve(MessageIds.ClientHello, MessageChannel.Bulk));
    }

    [Fact]
    public void Response_ReadsAMultiSegmentPayload()
    {
        var payload = Encode(Header(sequence: 30, baseline: 0, flags: SnapshotFlags.Keyframe));
        var encoded = EncodeResponse(new KeyframeResponseData(Zone, 30, payload));

        for (var split = 1; split < encoded.Length; split++)
        {
            var result = KeyframeCodec.ReadResponse(MultiSegment(encoded, split));

            Assert.True(result.Success, "split at " + split);
            Assert.Equal(Zone, result.Response.Zone);
            Assert.Equal(30u, result.Response.SnapshotSequence);
            Assert.Equal(payload, result.Response.Payload.ToArray());
        }
    }

    [Fact]
    public void Response_RejectsAnOversizeEncodedPayloadBeforeCopying()
    {
        var length = KeyframeCodec.ResponseHeaderSize + KeyframeCodec.MaxKeyframeBytes + 1;
        var buffer = new byte[length];
        Zone.Value.TryWriteBytes(buffer.AsSpan(0, 16));
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(20), KeyframeCodec.MaxKeyframeBytes);
        var encoded = MultiSegment(buffer, 16);

        _ = KeyframeCodec.ReadResponse(encoded);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = KeyframeCodec.ReadResponse(encoded);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.OversizeKeyframe, result.Error?.Code);
        Assert.True(
            allocated < 256 * 1024,
            "The decoder allocated " + allocated + " byte(s) before rejecting an oversize response."
        );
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
    public void KeyframeMessageIds_AreReservedWithDocumentedUndeclaredGap()
    {
        // Ids 9 and 10 are reserved by this package. W7-F owns the schema
        // declaration in MessageRegistry; until it lands MessageChannels.TryGet
        // rejects the ids and the channel resolver falls back. Both states are
        // legal for W5-D, so this test asserts the reservation and the resolver
        // contract instead of hard-failing when W7-F declares the messages.
        Assert.Equal(9, SnapshotChannels.KeyframeRequestMessageId);
        Assert.Equal(10, SnapshotChannels.KeyframeResponseMessageId);
        Assert.NotEqual(SnapshotChannels.KeyframeRequestMessageId, SnapshotChannels.KeyframeResponseMessageId);

        var requestDeclared = MessageChannels.TryGet(SnapshotChannels.KeyframeRequestMessageId, out var requestChannel);
        var responseDeclared = MessageChannels.TryGet(
            SnapshotChannels.KeyframeResponseMessageId,
            out var responseChannel
        );

        Assert.Equal(requestDeclared ? requestChannel : MessageChannel.Control, SnapshotChannels.KeyframeRequest);
        Assert.Equal(responseDeclared ? responseChannel : MessageChannel.Bulk, SnapshotChannels.KeyframeResponse);
    }

    private static byte[] EncodeRequest(in KeyframeRequestData request)
    {
        var writer = new ArrayBufferWriter<byte>();
        KeyframeCodec.WriteRequest(writer, request);
        return writer.WrittenSpan.ToArray();
    }

    private static byte[] EncodeResponse(in KeyframeResponseData response)
    {
        var writer = new ArrayBufferWriter<byte>();
        KeyframeCodec.WriteResponse(writer, response);
        return writer.WrittenSpan.ToArray();
    }
}
