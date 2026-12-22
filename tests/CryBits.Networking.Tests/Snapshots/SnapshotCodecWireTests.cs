using CryBits.Contracts.Events;
using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using static CryBits.Networking.Tests.Snapshots.SnapshotTestData;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>
/// Wire-level snapshot behavior: golden bytes, multi-segment payloads, component
/// id masking, deterministic alias ordering, and malformed envelopes.
/// </summary>
public sealed class SnapshotCodecWireTests
{
    [Fact]
    public void FixedMixedSnapshot_MatchesGoldenWireBytes()
    {
        var zone = new ZoneId(new Guid("01020304-0506-0708-090a-0b0c0d0e0f10"));
        var header = new SnapshotHeader(
            0x0102030405060708,
            0x11223344,
            0x55667788,
            0x99AABBCC,
            zone,
            SnapshotFlags.None);
        EntitySpawnSnapshot[] spawns =
        [
            new(
                new WireEntityId(9),
                KeyTwo,
                EntityKind.Npc,
                ComponentSet(
                    (SnapshotComponentId.Position, [0xAA, 0xBB]),
                    (SnapshotComponentId.Movement, [0x04]),
                    (SnapshotComponentId.Vitals, [0x05]),
                    (SnapshotComponentId.Appearance, [0x06]),
                    (SnapshotComponentId.NpcState, [0xCC]))),
            new(
                new WireEntityId(2),
                KeyOne,
                EntityKind.Player,
                ComponentSet(
                    (SnapshotComponentId.Position, [1, 2, 3]),
                    (SnapshotComponentId.Movement, [4]),
                    (SnapshotComponentId.Vitals, [5]),
                    (SnapshotComponentId.Appearance, [6]),
                    (SnapshotComponentId.PlayerProfile, [7]))),
        ];
        EntityUpdateSnapshot[] updates =
        [
            new(
                new WireEntityId(5),
                SnapshotComponentId.Mask(SnapshotComponentId.Position),
                ComponentSet((SnapshotComponentId.Position, [0x0F]))),
        ];

        byte[] payload = Encode(header, spawns, updates, [Despawn(7)]);

        const string Expected =
            "08070605040302014433221188776655ccbbaa990403020106050807090a0b0c0d0e0f10" +
            "00000000000000000000000000000000" +
            "000200020000001111111111111111111111111111111109000000222222222222222222" +
            "22222222222222020009000000011a0001000200aabb0200010004030001000504000100" +
            "0606000100cc02000000001b000100030001020302000100040300010005040001000605" +
            "0001000701000500000001000000000000000500010001000f010007000000";

        Assert.Equal(191, payload.Length);
        Assert.Equal(Expected, Convert.ToHexStringLower(payload));

        SnapshotReadResult decoded = Decode(payload);
        Assert.True(decoded.Success);
        Assert.Equal(header, decoded.Header);
        Assert.Equal(2, decoded.Spawns.Count);
        Assert.Equal(9u, decoded.Spawns[0].Id.Value);
        Assert.Equal(2u, decoded.Spawns[1].Id.Value);
        Assert.Equal(5u, Assert.Single(decoded.Updates).Id.Value);
        Assert.Equal(7u, Assert.Single(decoded.Despawns).Id.Value);
    }

    [Fact]
    public void Read_AcceptsAMultiSegmentPayload()
    {
        byte[] payload = Encode(
            Header(sequence: 12, baseline: 11),
            [Spawn(2, KeyTwo, EntityKind.Npc), Spawn(1, KeyOne)],
            [Update(3, SnapshotComponentId.Mask(SnapshotComponentId.Vitals), (SnapshotComponentId.Vitals, [9, 9]))],
            [Despawn(4)]);

        for (int split = 1; split < payload.Length; split++)
        {
            SnapshotReadResult result = SnapshotCodec.Read(MultiSegment(payload, split));

            Assert.True(result.Success, "split at " + split.ToString(CultureInfo.InvariantCulture));
            Assert.Equal(2, result.Spawns.Count);
            Assert.Single(result.Updates);
            Assert.Single(result.Despawns);
        }
    }

    [Fact]
    public void Read_AcceptsATrailingByteAlignedMultiSegmentPayload()
    {
        byte[] payload = Encode(Header());

        SnapshotReadResult result = SnapshotCodec.Read(MultiSegment(payload, SnapshotCodec.HeaderSize));

        Assert.True(result.Success);
        Assert.Empty(result.Spawns);
    }

    [Fact]
    public void EveryKnownComponentId_OwnsItsMaskBit()
    {
        for (ushort id = SnapshotComponentId.Position; id <= SnapshotComponentId.Highest; id++)
        {
            ulong expected = 1UL << (id - 1);
            Assert.Equal(expected, SnapshotComponentId.Mask(id));

            EntityUpdateSnapshot update = Update(id, expected, (id, [0x5A]));
            SnapshotReadResult result = Decode(Encode(Header(), updates: [update]));

            Assert.True(result.Success, "component " + id.ToString(CultureInfo.InvariantCulture));
            Assert.Equal(expected, Assert.Single(result.Updates).ComponentMask);
            Assert.Equal(update.Components.ToArray(), Assert.Single(result.Updates).Components.ToArray());
        }
    }

    [Fact]
    public void ComponentIdAbove64_IsNotMaskable()
    {
        const ushort Unmaskable = 65;

        Assert.Equal(0UL, SnapshotComponentId.Mask(Unmaskable));
        Assert.False(SnapshotComponentId.IsKnown(Unmaskable));
        Assert.Equal(0UL, SnapshotComponentId.Mask(0));

        EntityUpdateSnapshot update = Update(1, 0, (Unmaskable, [0xAB]));
        SnapshotReadResult result = Decode(Encode(Header(), updates: [update]));

        Assert.True(result.Success);
        Assert.Equal(0UL, Assert.Single(result.Updates).ComponentMask);
    }

    [Fact]
    public void KnownMask_CoversEveryDeclaredId()
    {
        ulong expected = 0;
        for (ushort id = SnapshotComponentId.Position; id <= SnapshotComponentId.Highest; id++)
        {
            expected |= 1UL << (id - 1);
        }

        Assert.Equal(expected, SnapshotComponentId.KnownMask);
        Assert.Equal(0UL, SnapshotComponentId.KnownMask & ~expected);
        Assert.NotEqual(0UL, SnapshotComponentId.Mask((ushort)(SnapshotComponentId.Highest + 1)));
    }

    [Fact]
    public void UnknownMaskableComponentId_IsPreservedAndDecodes()
    {
        // Id 17 is unknown to this build but maskable: a newer server may declare it.
        const ushort UnknownMaskable = SnapshotComponentId.Highest + 1;
        ulong unknownBit = SnapshotComponentId.Mask(UnknownMaskable);
        ulong mask = unknownBit | SnapshotComponentId.Mask(SnapshotComponentId.Position);

        byte[] payload = new SnapshotWireBuilder()
            .Update(
                1,
                mask,
                ComponentSet(
                    (UnknownMaskable, [0xAA]),
                    (SnapshotComponentId.Position, [0x01])))
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.True(result.Success, result.Error?.ToString());
        EntityUpdateSnapshot update = Assert.Single(result.Updates);
        Assert.Equal(mask, update.ComponentMask);
        Assert.Equal(unknownBit, update.ComponentMask & unknownBit);
    }

    [Fact]
    public void MaskMissingAKnownComponent_IsStillRejected()
    {
        // Position is carried but the mask omits its bit, so a known bit is missing.
        ulong mask = SnapshotComponentId.Mask(SnapshotComponentId.Movement);

        byte[] payload = new SnapshotWireBuilder()
            .Update(
                1,
                mask,
                ComponentSet(
                    (SnapshotComponentId.Position, [0x01]),
                    (SnapshotComponentId.Movement, [0x02])))
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.ComponentMaskMismatch, result.Error?.Code);
    }

    [Fact]
    public void AliasSection_IsSortedRegardlessOfSpawnOrder()
    {
        byte[] forward = Encode(Header(), [Spawn(2, KeyOne), Spawn(9, KeyTwo, EntityKind.Npc)]);
        byte[] reversed = Encode(Header(), [Spawn(9, KeyTwo, EntityKind.Npc), Spawn(2, KeyOne)]);

        Assert.Equal(AliasSection(forward), AliasSection(reversed));
        ReadOnlySpan<byte> aliases = AliasSection(forward);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(aliases));
        Assert.Equal(9u, BinaryPrimitives.ReadUInt32LittleEndian(aliases.Slice(20)));
    }

    [Fact]
    public void FullMixedSnapshot_IsByteIdenticalAcrossEncodes()
    {
        EntitySpawnSnapshot[] spawns = [Spawn(9, KeyTwo, EntityKind.Npc), Spawn(2, KeyOne)];
        EntityUpdateSnapshot[] updates =
        [
            Update(5, SnapshotComponentId.Mask(SnapshotComponentId.Position), (SnapshotComponentId.Position, [1])),
        ];
        EntityDespawnSnapshot[] despawns = [Despawn(7)];

        byte[] first = Encode(Header(sequence: 12, baseline: 11), spawns, updates, despawns);
        byte[] second = Encode(Header(sequence: 12, baseline: 11), spawns, updates, despawns);

        Assert.Equal(first, second);
    }

    [Fact]
    public void TooManyComponents_IsRejected()
    {
        var entries = new (ushort Id, byte[] Body)[66];
        entries[0] = (SnapshotComponentId.Position, [1]);
        for (int i = 1; i < entries.Length; i++)
        {
            entries[i] = ((ushort)(1000 + i), []);
        }

        byte[] payload = new SnapshotWireBuilder()
            .Alias(1, KeyOne)
            .Spawn(1, (byte)EntityKind.Player, ComponentSet(entries))
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.TooManyComponents, result.Error?.Code);
    }

    [Fact]
    public void TruncatedComponent_IsRejected()
    {
        byte[] truncated = [0x01, 0x00, 0x05, 0x00, 0x01];
        byte[] payload = new SnapshotWireBuilder()
            .Alias(1, KeyOne)
            .Spawn(1, (byte)EntityKind.Player, truncated)
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.TruncatedComponent, result.Error?.Code);
    }

    [Fact]
    public void DuplicateComponent_IsRejected()
    {
        byte[] payload = new SnapshotWireBuilder()
            .Alias(1, KeyOne)
            .Spawn(
                1,
                (byte)EntityKind.Player,
                ComponentSet(
                    (SnapshotComponentId.Position, [1]),
                    (SnapshotComponentId.Position, [2])))
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.DuplicateComponent, result.Error?.Code);
    }

    [Fact]
    public void TooManyEntities_IsRejected()
    {
        byte[] payload = new SnapshotWireBuilder()
            .DeclareCounts(spawns: SnapshotCodecOptions.MaxEntitiesPerSectionDefault + 1)
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.TooManyEntities, result.Error?.Code);
    }

    [Fact]
    public void DuplicateDespawn_IsRejected()
    {
        byte[] payload = new SnapshotWireBuilder()
            .Despawn(1)
            .Despawn(1)
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.DuplicateEntity, result.Error?.Code);
    }

    [Fact]
    public void DuplicateDespawn_IsRejectedByTheEncoder()
    {
        Assert.Throws<ArgumentException>(() =>
            Encode(Header(), despawns: [Despawn(1), Despawn(1)]));
    }

    private static ReadOnlySpan<byte> AliasSection(byte[] payload)
    {
        ushort count = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(SnapshotCodec.HeaderSize));
        return payload.AsSpan(SnapshotCodec.HeaderSize + sizeof(ushort), count * 20);
    }
}
