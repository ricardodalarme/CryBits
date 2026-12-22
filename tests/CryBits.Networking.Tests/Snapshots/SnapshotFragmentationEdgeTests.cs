using System.Buffers;
using CryBits.Networking.Snapshots;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>
/// Fragment boundaries at the protocol limits, duplicate completed sets, and
/// wrap-around sequence ordering.
/// </summary>
public sealed class SnapshotFragmentationEdgeTests
{
    private static readonly SnapshotFragmentOptions TenByteFragments = new(10, 4096);

    [Fact]
    public void Split_RejectsSixtyFiveFragments()
    {
        SnapshotFragmentationResult result = SnapshotFragmenter.Split(
            1,
            Payload(65 * 10),
            new SnapshotFragmentOptions(10, 65 * 10));

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.SnapshotTooLarge, result.Error?.Code);
    }

    [Fact]
    public void Split_AcceptsTheSixtyFourFragmentBoundary()
    {
        byte[] payload = Payload(64 * 10);

        SnapshotFragmentationResult result = SnapshotFragmenter.Split(
            1,
            payload,
            new SnapshotFragmentOptions(10, 64 * 10));

        Assert.True(result.Success);
        Assert.Equal(64, result.Fragments.Count);
        Assert.Equal(0, result.Fragments[0].FragmentIndex);
        Assert.Equal(63, result.Fragments[^1].FragmentIndex);
        Assert.All(result.Fragments, fragment => Assert.Equal(64, fragment.FragmentCount));
    }

    [Fact]
    public void Split_EmptyPayload_ProducesOneEmptyFragment()
    {
        SnapshotFragmentationResult result = SnapshotFragmenter.Split(3, ReadOnlyMemory<byte>.Empty);

        Assert.True(result.Success);
        SnapshotFragment fragment = Assert.Single(result.Fragments);
        Assert.Equal(0, fragment.FragmentIndex);
        Assert.Equal(1, fragment.FragmentCount);
        Assert.Empty(fragment.Payload.ToArray());
    }

    [Fact]
    public void Reassembler_EmptyPayloadFragment_Completes()
    {
        var reassembler = new SnapshotReassembler();

        Assert.True(reassembler.TryAdd(
            new SnapshotFragment(3, 0, 1, ReadOnlyMemory<byte>.Empty),
            0,
            out ReassembledSnapshot? snapshot,
            out SnapshotError? error));

        Assert.Null(error);
        Assert.NotNull(snapshot);
        Assert.Empty(snapshot.Value.Payload.ToArray());
        Assert.Equal(0, reassembler.PendingSets);
    }

    [Fact]
    public void FragmentCodec_RejectsFragmentCountSixtyFive()
    {
        byte[] encoded = Encode(new SnapshotFragment(1, 0, 1, Payload(4)));
        encoded[5] = 65;

        SnapshotFragmentReadResult result = SnapshotFragmentCodec.Read(new ReadOnlySequence<byte>(encoded));

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.InvalidFragmentCount, result.Error?.Code);
    }

    [Fact]
    public void Reassembler_RejectsFragmentCountSixtyFive()
    {
        var reassembler = new SnapshotReassembler();

        Assert.False(reassembler.TryAdd(
            new SnapshotFragment(1, 0, 65, Payload(4)),
            0,
            out _,
            out SnapshotError? error));

        Assert.Equal(SnapshotErrorCode.InvalidFragmentCount, error?.Code);
    }

    [Fact]
    public void Reassembler_FragmentCountMismatchAfterFirstFragment_IsRejected()
    {
        var reassembler = new SnapshotReassembler();

        Assert.True(reassembler.TryAdd(new SnapshotFragment(1, 0, 2, Payload(4)), 0, out _, out _));
        Assert.False(reassembler.TryAdd(new SnapshotFragment(1, 1, 3, Payload(4)), 0, out _, out SnapshotError? error));

        Assert.Equal(SnapshotErrorCode.FragmentCountMismatch, error?.Code);
        Assert.Equal(1, reassembler.PendingSets);
    }

    [Fact]
    public void Reassembler_DuplicateCompletedSet_DoesNotProduceASecondSnapshot()
    {
        byte[] payload = Payload(25);
        IReadOnlyList<SnapshotFragment> fragments = SnapshotFragmenter.Split(
            4,
            payload,
            TenByteFragments).Fragments;
        var reassembler = new SnapshotReassembler();

        ReassembledSnapshot? first = null;
        foreach (SnapshotFragment fragment in fragments)
        {
            Assert.True(reassembler.TryAdd(fragment, 0, out ReassembledSnapshot? completed, out _));
            first ??= completed;
        }

        Assert.NotNull(first);
        Assert.Equal(payload, first.Value.Payload.ToArray());

        ReassembledSnapshot? duplicate = null;
        foreach (SnapshotFragment fragment in fragments)
        {
            Assert.True(reassembler.TryAdd(fragment, 0, out ReassembledSnapshot? completed, out _));
            duplicate ??= completed;
        }

        Assert.Null(duplicate);
        Assert.Equal(0, reassembler.PendingSets);
    }

    [Fact]
    public void Reassembler_SequenceWrap_AcceptsTheNewerSet()
    {
        var reassembler = new SnapshotReassembler();

        Assert.True(reassembler.TryAdd(new SnapshotFragment(uint.MaxValue, 0, 2, Payload(4)), 0, out _, out _));
        Assert.True(reassembler.TryAdd(new SnapshotFragment(uint.MaxValue, 1, 2, Payload(4)), 0, out ReassembledSnapshot? last, out _));
        Assert.Equal(uint.MaxValue, last?.SnapshotSequence);

        Assert.True(reassembler.TryAdd(new SnapshotFragment(0, 0, 1, Payload(4)), 0, out ReassembledSnapshot? wrapped, out SnapshotError? error));

        Assert.Null(error);
        Assert.NotNull(wrapped);
        Assert.Equal(0u, wrapped.Value.SnapshotSequence);
        Assert.Equal(0, reassembler.PendingSets);
    }

    [Fact]
    public void Reassembler_SequenceWrap_RejectsTheStalePreWrapSet()
    {
        var reassembler = new SnapshotReassembler();

        Assert.True(reassembler.TryAdd(new SnapshotFragment(0, 0, 1, Payload(4)), 0, out _, out _));
        Assert.False(reassembler.TryAdd(
            new SnapshotFragment(uint.MaxValue, 0, 1, Payload(4)),
            0,
            out _,
            out SnapshotError? error));

        Assert.Equal(SnapshotErrorCode.SupersededSnapshot, error?.Code);
    }

    private static byte[] Payload(int length)
    {
        var payload = new byte[length];
        for (int i = 0; i < length; i++)
        {
            payload[i] = (byte)(i * 31);
        }

        return payload;
    }

    private static byte[] Encode(in SnapshotFragment fragment)
    {
        var writer = new ArrayBufferWriter<byte>();
        SnapshotFragmentCodec.Write(writer, fragment);
        return writer.WrittenSpan.ToArray();
    }
}
