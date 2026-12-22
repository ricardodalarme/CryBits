using System.Buffers;
using CryBits.Networking.Snapshots;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>Snapshot fragmentation and reassembly behavior.</summary>
public sealed class SnapshotFragmentationTests
{
    private static readonly SnapshotFragmentOptions SmallFragments = new(1024, 64 * 1024);

    [Fact]
    public void Split_SmallPayload_ProducesOneFragment()
    {
        byte[] payload = Payload(100);

        SnapshotFragmentationResult result = SnapshotFragmenter.Split(7, payload);

        Assert.True(result.Success);
        SnapshotFragment fragment = Assert.Single(result.Fragments);
        Assert.Equal(7u, fragment.SnapshotSequence);
        Assert.Equal(0, fragment.FragmentIndex);
        Assert.Equal(1, fragment.FragmentCount);
        Assert.Equal(payload, fragment.Payload.ToArray());
    }

    [Fact]
    public void Split_LargePayload_ProducesOrderedFragments()
    {
        byte[] payload = Payload(2500);

        SnapshotFragmentationResult result = SnapshotFragmenter.Split(9, payload, SmallFragments);

        Assert.True(result.Success);
        Assert.Equal(3, result.Fragments.Count);
        var joined = new List<byte>();
        for (int i = 0; i < result.Fragments.Count; i++)
        {
            SnapshotFragment fragment = result.Fragments[i];
            Assert.Equal((byte)i, fragment.FragmentIndex);
            Assert.Equal(3, fragment.FragmentCount);
            Assert.True(fragment.Payload.Length <= SmallFragments.MaxFragmentPayloadBytes);
            joined.AddRange(fragment.Payload.ToArray());
        }

        Assert.Equal(payload, joined);
    }

    [Fact]
    public void Split_IsDeterministic()
    {
        byte[] payload = Payload(3000);

        SnapshotFragmentationResult first = SnapshotFragmenter.Split(11, payload, SmallFragments);
        SnapshotFragmentationResult second = SnapshotFragmenter.Split(11, payload, SmallFragments);

        Assert.Equal(first.Fragments.Count, second.Fragments.Count);
        for (int i = 0; i < first.Fragments.Count; i++)
        {
            Assert.Equal(first.Fragments[i].Payload.ToArray(), second.Fragments[i].Payload.ToArray());
        }
    }

    [Fact]
    public void Split_RejectsPayloadLargerThanReassemblyLimit()
    {
        SnapshotFragmentationResult result = SnapshotFragmenter.Split(
            1,
            Payload(101),
            new SnapshotFragmentOptions(10, 100));

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.SnapshotTooLarge, result.Error?.Code);
    }

    [Fact]
    public void Split_RejectsMoreThanTheMaximumFragmentCount()
    {
        SnapshotFragmentationResult result = SnapshotFragmenter.Split(
            1,
            Payload(800),
            new SnapshotFragmentOptions(10, 1000));

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.SnapshotTooLarge, result.Error?.Code);
    }

    [Fact]
    public void FragmentCodec_RoundTrips()
    {
        SnapshotFragment fragment = new(42, 1, 3, Payload(16));

        byte[] encoded = Encode(fragment);
        SnapshotFragmentReadResult result = SnapshotFragmentCodec.Read(new ReadOnlySequence<byte>(encoded));

        Assert.True(result.Success);
        Assert.Equal(fragment.SnapshotSequence, result.Fragment.SnapshotSequence);
        Assert.Equal(fragment.FragmentIndex, result.Fragment.FragmentIndex);
        Assert.Equal(fragment.FragmentCount, result.Fragment.FragmentCount);
        Assert.Equal(fragment.Payload.ToArray(), result.Fragment.Payload.ToArray());
    }

    [Fact]
    public void FragmentCodec_RejectsInvalidFragmentCount()
    {
        byte[] encoded = Encode(new SnapshotFragment(1, 0, 1, Payload(4)));
        encoded[5] = 0;

        SnapshotFragmentReadResult result = SnapshotFragmentCodec.Read(new ReadOnlySequence<byte>(encoded));

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.InvalidFragmentCount, result.Error?.Code);
    }

    [Fact]
    public void FragmentCodec_RejectsInvalidFragmentIndex()
    {
        byte[] encoded = Encode(new SnapshotFragment(1, 0, 1, Payload(4)));
        encoded[4] = 1;

        SnapshotFragmentReadResult result = SnapshotFragmentCodec.Read(new ReadOnlySequence<byte>(encoded));

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.InvalidFragmentIndex, result.Error?.Code);
    }

    [Fact]
    public void FragmentCodec_RejectsOversizeFragment()
    {
        SnapshotFragment fragment = new(1, 0, 1, Payload(20));
        byte[] encoded = Encode(fragment);
        var options = new SnapshotFragmentOptions(10, 1000);

        SnapshotFragmentReadResult result = SnapshotFragmentCodec.Read(new ReadOnlySequence<byte>(encoded), options);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.OversizeFragment, result.Error?.Code);
    }

    [Fact]
    public void FragmentCodec_RejectsTruncatedAndTrailingBytes()
    {
        byte[] encoded = Encode(new SnapshotFragment(1, 0, 1, Payload(8)));

        SnapshotFragmentReadResult truncated = SnapshotFragmentCodec.Read(
            new ReadOnlySequence<byte>(encoded.AsSpan(0, encoded.Length - 1).ToArray()));
        SnapshotFragmentReadResult trailing = SnapshotFragmentCodec.Read(
            new ReadOnlySequence<byte>([.. encoded, 0]));

        Assert.False(truncated.Success);
        Assert.Equal(SnapshotErrorCode.TruncatedPayload, truncated.Error?.Code);
        Assert.False(trailing.Success);
        Assert.Equal(SnapshotErrorCode.TruncatedPayload, trailing.Error?.Code);
    }

    [Fact]
    public void FragmentCodec_WriteRejectsInvalidFragments()
    {
        var writer = new ArrayBufferWriter<byte>();

        Assert.Throws<ArgumentException>(() =>
            SnapshotFragmentCodec.Write(writer, new SnapshotFragment(1, 0, 0, Payload(1))));
        Assert.Throws<ArgumentException>(() =>
            SnapshotFragmentCodec.Write(writer, new SnapshotFragment(1, 2, 2, Payload(1))));
        Assert.Throws<ArgumentException>(() =>
            SnapshotFragmentCodec.Write(writer, new SnapshotFragment(1, 0, 1, Payload(2000))));
    }

    [Fact]
    public void Reassembler_InOrder_Reassembles()
    {
        byte[] payload = Payload(2500);
        IReadOnlyList<SnapshotFragment> fragments = SnapshotFragmenter.Split(5, payload, SmallFragments).Fragments;
        var reassembler = new SnapshotReassembler(Options());

        ReassembledSnapshot? complete = null;
        foreach (SnapshotFragment fragment in fragments)
        {
            Assert.True(reassembler.TryAdd(fragment, 0, out ReassembledSnapshot? snapshot, out SnapshotError? error));
            Assert.Null(error);
            complete = snapshot ?? complete;
        }

        Assert.NotNull(complete);
        Assert.Equal(5u, complete.Value.SnapshotSequence);
        Assert.Equal(payload, complete.Value.Payload.ToArray());
        Assert.Equal(0, reassembler.PendingSets);
    }

    [Fact]
    public void Reassembler_OutOfOrder_Reassembles()
    {
        byte[] payload = Payload(2500);
        IReadOnlyList<SnapshotFragment> fragments = SnapshotFragmenter.Split(6, payload, SmallFragments).Fragments;
        var reassembler = new SnapshotReassembler(Options());
        ReassembledSnapshot? complete = null;

        for (int i = fragments.Count - 1; i >= 0; i--)
        {
            Assert.True(reassembler.TryAdd(fragments[i], 0, out ReassembledSnapshot? snapshot, out SnapshotError? error));
            Assert.Null(error);
            complete = snapshot ?? complete;
        }

        Assert.NotNull(complete);
        Assert.Equal(payload, complete.Value.Payload.ToArray());
    }

    [Fact]
    public void Reassembler_DuplicateFragment_IsIdempotent()
    {
        byte[] payload = Payload(2500);
        IReadOnlyList<SnapshotFragment> fragments = SnapshotFragmenter.Split(7, payload, SmallFragments).Fragments;
        var reassembler = new SnapshotReassembler(Options());

        Assert.True(reassembler.TryAdd(fragments[0], 0, out ReassembledSnapshot? first, out _));
        Assert.Null(first);
        Assert.True(reassembler.TryAdd(fragments[0], 0, out ReassembledSnapshot? duplicate, out SnapshotError? error));
        Assert.Null(duplicate);
        Assert.Null(error);

        ReassembledSnapshot? complete = null;
        for (int i = 1; i < fragments.Count; i++)
        {
            Assert.True(reassembler.TryAdd(fragments[i], 0, out ReassembledSnapshot? snapshot, out _));
            complete = snapshot ?? complete;
        }

        Assert.NotNull(complete);
        Assert.Equal(payload, complete.Value.Payload.ToArray());
    }

    [Fact]
    public void Reassembler_MissingFragment_IsDroppedAfterWindow()
    {
        IReadOnlyList<SnapshotFragment> fragments = SnapshotFragmenter.Split(
            8,
            Payload(2500),
            SmallFragments).Fragments;
        var reassembler = new SnapshotReassembler(Options());

        Assert.True(reassembler.TryAdd(fragments[0], 100, out _, out _));
        Assert.Equal(1, reassembler.PendingSets);

        Assert.Empty(reassembler.DropExpired(349));
        Assert.Single(reassembler.DropExpired(350));
        Assert.Equal(0, reassembler.PendingSets);
    }

    [Fact]
    public void Reassembler_RejectsMalformedFragments()
    {
        var reassembler = new SnapshotReassembler(Options());

        Assert.False(reassembler.TryAdd(new SnapshotFragment(1, 0, 0, Payload(1)), 0, out _, out SnapshotError? countError));
        Assert.Equal(SnapshotErrorCode.InvalidFragmentCount, countError?.Code);

        Assert.False(reassembler.TryAdd(new SnapshotFragment(1, 2, 2, Payload(1)), 0, out _, out SnapshotError? indexError));
        Assert.Equal(SnapshotErrorCode.InvalidFragmentIndex, indexError?.Code);

        Assert.False(reassembler.TryAdd(new SnapshotFragment(1, 0, 1, Payload(2000)), 0, out _, out SnapshotError? sizeError));
        Assert.Equal(SnapshotErrorCode.OversizeFragment, sizeError?.Code);
    }

    [Fact]
    public void Reassembler_RejectsSetThatGrowsPastSnapshotLimit()
    {
        var options = new SnapshotReassemblyOptions(250, 8, 6, 10);
        var reassembler = new SnapshotReassembler(options);

        Assert.True(reassembler.TryAdd(new SnapshotFragment(1, 0, 2, Payload(6)), 0, out _, out _));
        Assert.False(reassembler.TryAdd(new SnapshotFragment(1, 1, 2, Payload(6)), 0, out _, out SnapshotError? error));
        Assert.Equal(SnapshotErrorCode.OversizeSnapshot, error?.Code);
    }

    [Fact]
    public void Reassembler_NewerSnapshotSupersedesIncompleteOlder()
    {
        var reassembler = new SnapshotReassembler(Options());

        Assert.True(reassembler.TryAdd(new SnapshotFragment(1, 0, 2, Payload(10)), 0, out _, out _));
        Assert.True(reassembler.TryAdd(new SnapshotFragment(2, 0, 2, Payload(10)), 0, out _, out _));
        Assert.Equal(1, reassembler.PendingSets);

        Assert.True(reassembler.TryAdd(new SnapshotFragment(2, 1, 2, Payload(10)), 0, out ReassembledSnapshot? snapshot, out _));
        Assert.NotNull(snapshot);
        Assert.Equal(2u, snapshot.Value.SnapshotSequence);

        Assert.False(reassembler.TryAdd(new SnapshotFragment(1, 1, 2, Payload(10)), 0, out _, out SnapshotError? stale));
        Assert.Equal(SnapshotErrorCode.SupersededSnapshot, stale?.Code);
    }

    [Fact]
    public void Reassembler_BoundsPendingSetsByDroppingTheOldest()
    {
        var options = new SnapshotReassemblyOptions(250, 1, 1024, 64 * 1024);
        var reassembler = new SnapshotReassembler(options);

        Assert.True(reassembler.TryAdd(new SnapshotFragment(1, 0, 2, Payload(4)), 0, out _, out _));
        Assert.True(reassembler.TryAdd(new SnapshotFragment(2, 0, 2, Payload(4)), 0, out _, out _));
        Assert.Equal(1, reassembler.PendingSets);

        Assert.True(reassembler.TryAdd(new SnapshotFragment(2, 1, 2, Payload(4)), 0, out ReassembledSnapshot? snapshot, out _));
        Assert.NotNull(snapshot);
        Assert.Equal(2u, snapshot.Value.SnapshotSequence);
    }

    [Fact]
    public void Reassembler_Reset_DropsEverything()
    {
        var reassembler = new SnapshotReassembler(Options());
        Assert.True(reassembler.TryAdd(new SnapshotFragment(1, 0, 2, Payload(4)), 0, out _, out _));

        reassembler.Reset();

        Assert.Equal(0, reassembler.PendingSets);
        Assert.True(reassembler.TryAdd(new SnapshotFragment(1, 1, 2, Payload(4)), 0, out _, out _));
        Assert.Equal(1, reassembler.PendingSets);
    }

    private static SnapshotReassemblyOptions Options()
    {
        return new SnapshotReassemblyOptions(
            250,
            8,
            SmallFragments.MaxFragmentPayloadBytes,
            SmallFragments.MaxSnapshotBytes);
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
