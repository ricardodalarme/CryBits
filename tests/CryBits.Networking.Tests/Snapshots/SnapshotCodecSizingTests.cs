using CryBits.Contracts.Common;
using System.Buffers;
using CryBits.Networking.Snapshots;
using static CryBits.Networking.Tests.Snapshots.SnapshotTestData;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>
/// Encoder size accounting and decoder envelope limits: the reported allocation
/// must be the exact encoded size, and an oversize component set must fail with a
/// documented exception instead of an overflow.
/// </summary>
public sealed class SnapshotCodecSizingTests
{
    private static EntitySpawnSnapshot[] MixedSpawns() =>
    [
        Spawn(9, KeyTwo, EntityKind.Npc),
        Spawn(2, KeyOne),
    ];

    private static EntityUpdateSnapshot[] MixedUpdates() =>
    [
        Update(5, SnapshotComponentId.Mask(SnapshotComponentId.Position), (SnapshotComponentId.Position, [0x0f])),
    ];

    [Fact]
    public void EmptySnapshot_EncodedSizeIsHeaderPlusFourSectionCounts()
    {
        byte[] payload = Encode(Header());

        Assert.Equal(SnapshotCodec.HeaderSize + (4 * sizeof(ushort)), payload.Length);
    }

    [Fact]
    public void Write_ReservesExactlyTheEncodedSize()
    {
        byte[] measured = Encode(Header(sequence: 12, baseline: 11), MixedSpawns(), MixedUpdates(), [Despawn(7)]);
        var writer = new ExactSizeBufferWriter(measured.Length);

        SnapshotCodec.Write(
            writer,
            Header(sequence: 12, baseline: 11),
            MixedSpawns(),
            MixedUpdates(),
            [Despawn(7)]);

        Assert.Equal(measured, writer.WrittenSpan.ToArray());
        SnapshotReadResult decoded = Decode(writer.WrittenSpan);
        Assert.True(decoded.Success);
        Assert.Equal(2, decoded.Spawns.Count);
        Assert.Single(decoded.Updates);
        Assert.Single(decoded.Despawns);
    }

    [Fact]
    public void Write_AcceptsMaxSnapshotBytesEqualToTheEncodedSize()
    {
        byte[] measured = Encode(Header(), MixedSpawns(), MixedUpdates(), [Despawn(7)]);
        SnapshotCodecOptions exact = Options(measured.Length);

        byte[] encoded = Encode(Header(), MixedSpawns(), MixedUpdates(), [Despawn(7)], exact);

        Assert.Equal(measured, encoded);
    }

    [Fact]
    public void Write_RejectsMaxSnapshotBytesOneByteBelowTheEncodedSize()
    {
        byte[] measured = Encode(Header(), MixedSpawns(), MixedUpdates(), [Despawn(7)]);
        SnapshotCodecOptions tight = Options(measured.Length - 1);

        Assert.Throws<ArgumentException>(() =>
            Encode(Header(), MixedSpawns(), MixedUpdates(), [Despawn(7)], tight));
    }

    [Fact]
    public void Write_EmptySnapshotAtTightLimitSucceedsAtTheEncodedSize()
    {
        int size = SnapshotCodec.HeaderSize + (4 * sizeof(ushort));

        byte[] encoded = Encode(Header(), options: Options(size));

        Assert.Equal(size, encoded.Length);
        Assert.True(Decode(encoded).Success);
    }

    [Fact]
    public void Write_EmptySnapshotOneByteBelowTheEncodedSizeIsRejected()
    {
        int size = SnapshotCodec.HeaderSize + (4 * sizeof(ushort)) - 1;

        Assert.Throws<ArgumentException>(() => Encode(Header(), options: Options(size)));
    }

    [Fact]
    public void Write_RejectsComponentSetPastTheU16LengthField()
    {
        byte[] oversized = ComponentSet((SnapshotComponentId.Position, new byte[ushort.MaxValue - 3]));
        Assert.Equal(ushort.MaxValue + 1, oversized.Length);

        Assert.Throws<ArgumentException>(() =>
            Encode(Header(), [Spawn(1, KeyOne, components: oversized)]));
        Assert.Throws<ArgumentException>(() =>
            Encode(Header(), updates: [Update(1, SnapshotComponentId.Mask(SnapshotComponentId.Position), (SnapshotComponentId.Position, new byte[ushort.MaxValue - 3]))]));
    }

    [Fact]
    public void Read_RejectsMaskSupersetForKnownComponents()
    {
        ulong superset = SnapshotComponentId.Mask(SnapshotComponentId.Position)
            | SnapshotComponentId.Mask(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>());
        byte[] payload = new SnapshotWireBuilder()
            .Update(1, superset, ComponentSet((SnapshotComponentId.Position, [1])))
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.ComponentMaskMismatch, result.Error?.Code);
    }

    [Fact]
    public void Write_RejectsMaskSupersetForKnownComponents()
    {
        ulong superset = SnapshotComponentId.Mask(SnapshotComponentId.Position)
            | SnapshotComponentId.Mask(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>());

        Assert.Throws<ArgumentException>(() =>
            Encode(Header(), updates: [Update(1, superset, (SnapshotComponentId.Position, [1]))]));
    }

    private static SnapshotCodecOptions Options(int maxBytes)
    {
        return new SnapshotCodecOptions(
            maxBytes,
            SnapshotCodecOptions.MaxEntitiesPerSectionDefault,
            SnapshotCodecOptions.MaxComponentsPerEntityDefault,
            SnapshotSpawnPolicy.Default);
    }

    /// <summary>
    /// Buffer writer that hands out exactly the requested span, so reserving even
    /// one byte too few (or too many) surfaces as a failure instead of silently
    /// working through a larger backing array.
    /// </summary>
    private sealed class ExactSizeBufferWriter : IBufferWriter<byte>
    {
        private readonly byte[] _buffer;
        private int _written;
        private int _lastRequest;

        internal ExactSizeBufferWriter(int size)
        {
            _buffer = new byte[size];
        }

        internal ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _written);

        public void Advance(int count)
        {
            if (count <= 0 || count > _lastRequest)
            {
                throw new InvalidOperationException(
                    "Advanced " + count + " byte(s) after requesting " + _lastRequest + ".");
            }

            if (count > _buffer.Length - _written)
            {
                throw new InvalidOperationException("Advance would exceed the exact buffer.");
            }

            _written += count;
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            throw new NotSupportedException("The snapshot codec only requests spans.");
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            int request = sizeHint <= 0 ? 1 : sizeHint;
            if (request > _buffer.Length - _written)
            {
                throw new InvalidOperationException(
                    "Requested " + request + " byte(s) with " + (_buffer.Length - _written) + " remaining.");
            }

            _lastRequest = request;
            return _buffer.AsSpan(_written, request);
        }
    }
}

/// <summary>Keyframe/update coupling and encoder mask strictness.</summary>
public sealed class SnapshotKeyframeContractTests
{
    private static EntityUpdateSnapshot[] OneUpdate() =>
    [
        Update(5, SnapshotComponentId.Mask(SnapshotComponentId.Position), (SnapshotComponentId.Position, [0x0f])),
    ];

    /// <summary>A keyframe's live set is its spawn set, so it cannot carry updates.</summary>
    [Fact]
    public void Write_RejectsKeyframeWithUpdates()
    {
        Assert.Throws<ArgumentException>(
            () => Encode(Header(flags: SnapshotFlags.Keyframe), updates: OneUpdate()));
    }

    /// <summary>A peer keyframe carrying updates is rejected structurally.</summary>
    [Fact]
    public void Read_RejectsKeyframeWithUpdates()
    {
        byte[] payload = Encode(Header(), updates: OneUpdate());
        payload[36] |= (byte)SnapshotFlags.Keyframe;

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.KeyframeUpdate, result.Error?.Code);
    }

    /// <summary>The encoder cannot emit a mask bit for a component this build does not declare.</summary>
    [Fact]
    public void Write_RejectsMaskBitForUndeclaredComponent()
    {
        ulong mask = SnapshotComponentId.Mask(SnapshotComponentId.Position) | (1UL << 40);

        Assert.Throws<ArgumentException>(
            () => Encode(Header(), updates: [Update(5, mask, (SnapshotComponentId.Position, [0x0f]))]));
    }
}
