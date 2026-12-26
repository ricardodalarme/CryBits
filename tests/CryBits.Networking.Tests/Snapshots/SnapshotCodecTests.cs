using CryBits.Contracts.Common;
using System.Buffers;
using System.Buffers.Binary;
using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using static CryBits.Networking.Tests.Snapshots.SnapshotTestData;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>Snapshot and delta wire codec behavior.</summary>
public sealed class SnapshotCodecTests
{
    [Fact]
    public void EmptySnapshot_RoundTrips()
    {
        byte[] payload = Encode(Header(sequence: 3, baseline: 2));

        SnapshotReadResult result = Decode(payload);

        Assert.True(result.Success);
        Assert.Null(result.Error);
        Assert.Equal(Header(sequence: 3, baseline: 2), result.Header);
        Assert.Empty(result.Spawns);
        Assert.Empty(result.Updates);
        Assert.Empty(result.Despawns);
    }

    [Theory]
    [InlineData(SnapshotFlags.None)]
    [InlineData(SnapshotFlags.Keyframe)]
    [InlineData(SnapshotFlags.Fragment)]
    [InlineData(SnapshotFlags.Keyframe | SnapshotFlags.HasSocial)]
    public void HeaderFlags_RoundTrip(SnapshotFlags flags)
    {
        SnapshotReadResult result = Decode(Encode(Header(flags: flags)));

        Assert.True(result.Success);
        Assert.Equal(flags, result.Header.Flags);
        Assert.Equal(Zone, result.Header.Zone);
        Assert.Equal(ServerTick, result.Header.ServerTick);
        Assert.Equal(AckInput, result.Header.AckInputSequence);
    }

    [Theory]
    [InlineData(EntityKind.Player)]
    [InlineData(EntityKind.Npc)]
    [InlineData(EntityKind.GroundItem)]
    [InlineData(EntityKind.Effect)]
    public void SpawnOnly_RoundTripsEachKind(EntityKind kind)
    {
        EntitySpawnSnapshot spawn = Spawn(7, KeyOne, kind);

        SnapshotReadResult result = Decode(Encode(Header(), [spawn]));

        Assert.True(result.Success);
        EntitySpawnSnapshot decoded = Assert.Single(result.Spawns);
        Assert.Equal(spawn.Id, decoded.Id);
        Assert.Equal(spawn.Key, decoded.Key);
        Assert.Equal(spawn.Kind, decoded.Kind);
        Assert.Equal(spawn.Components.ToArray(), decoded.Components.ToArray());
    }

    [Fact]
    public void UpdateOnly_RoundTripsWithoutAliases()
    {
        EntityUpdateSnapshot update = Update(
            5,
            SnapshotComponentId.Mask(SnapshotComponentId.Position) | SnapshotComponentId.Mask(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>()),
            (SnapshotComponentId.Position, [1, 2, 3]),
            (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>(), [4, 5]));

        SnapshotReadResult result = Decode(Encode(Header(), updates: [update]));

        Assert.True(result.Success);
        EntityUpdateSnapshot decoded = Assert.Single(result.Updates);
        Assert.Equal(update.Id, decoded.Id);
        Assert.Equal(update.ComponentMask, decoded.ComponentMask);
        Assert.Equal(update.Components.ToArray(), decoded.Components.ToArray());
        Assert.Empty(result.Spawns);
    }

    [Fact]
    public void DespawnOnly_RoundTrips()
    {
        SnapshotReadResult result = Decode(Encode(Header(), despawns: [Despawn(3), Despawn(1)]));

        Assert.True(result.Success);
        Assert.Equal([Despawn(3), Despawn(1)], result.Despawns);
    }

    [Fact]
    public void MixedSnapshot_RoundTripsInSectionOrder()
    {
        EntitySpawnSnapshot[] spawns =
        [
            Spawn(2, KeyTwo, EntityKind.Npc),
            Spawn(1, KeyOne, EntityKind.Player),
        ];
        EntityUpdateSnapshot[] updates =
        [
            Update(3, SnapshotComponentId.Mask(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>()), (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>(), [9, 9])),
        ];
        EntityDespawnSnapshot[] despawns = [Despawn(4)];

        SnapshotReadResult result = Decode(Encode(Header(sequence: 12, baseline: 11), spawns, updates, despawns));

        Assert.True(result.Success);
        Assert.Equal(2, result.Spawns.Count);
        Assert.Equal(2u, result.Spawns[0].Id.Value);
        Assert.Equal(1u, result.Spawns[1].Id.Value);
        Assert.Single(result.Updates);
        Assert.Equal(3u, Assert.Single(result.Updates).Id.Value);
        Assert.Equal(4u, Assert.Single(result.Despawns).Id.Value);
    }

    [Fact]
    public void SameInput_ProducesIdenticalBytes()
    {
        EntitySpawnSnapshot[] spawns =
        [
            Spawn(2, KeyTwo, EntityKind.Npc),
            Spawn(1, KeyOne),
        ];
        EntityUpdateSnapshot[] updates =
        [
            Update(3, SnapshotComponentId.Mask(SnapshotComponentId.Position), (SnapshotComponentId.Position, [7])),
        ];

        byte[] first = Encode(Header(), spawns, updates, [Despawn(4)]);
        byte[] second = Encode(Header(), spawns, updates, [Despawn(4)]);

        Assert.Equal(first, second);
    }

    [Fact]
    public void Aliases_AreWrittenOncePerSpawn()
    {
        byte[] payload = Encode(Header(), [Spawn(1, KeyOne), Spawn(2, KeyTwo, EntityKind.Npc)]);

        ushort aliasCount = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(SnapshotCodec.HeaderSize));
        Assert.Equal(2, aliasCount);
    }

    [Fact]
    public void UnknownComponentId_IsSkippedSafely()
    {
        byte[] components = ComponentSet(
            (SnapshotComponentId.Position, [1]),
            (SnapshotComponentId.Movement, [2]),
            (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>(), [3]),
            (SnapshotComponentId.Appearance, [4]),
            (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Characters.PlayerProfile>(), [5]),
            (60_000, [0xde, 0xad]));

        SnapshotReadResult result = Decode(Encode(Header(), [Spawn(1, KeyOne, components: components)]));

        Assert.True(result.Success);
        Assert.Equal(components, Assert.Single(result.Spawns).Components.ToArray());
    }

    [Fact]
    public void UnknownComponentId_InUpdateWithoutMaskBit_IsAccepted()
    {
        EntityUpdateSnapshot update = Update(9, 0, (60_000, [1, 2]));

        SnapshotReadResult result = Decode(Encode(Header(), updates: [update]));

        Assert.True(result.Success);
        Assert.Equal(0UL, Assert.Single(result.Updates).ComponentMask);
    }

    [Fact]
    public void UnknownAlias_IsRejectedAgainstSessionTable()
    {
        byte[] payload = Encode(Header(), updates: [Update(42, 0)]);

        SnapshotReadResult result = Decode(payload, new SnapshotAliasTable());

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.UnknownAlias, result.Error?.Code);
    }

    [Fact]
    public void Spawn_AddsAliasToSessionTableOnApply()
    {
        var aliases = new SnapshotAliasTable();
        SnapshotReadResult result = Decode(Encode(Header(), [Spawn(1, KeyOne)]), aliases);

        Assert.True(result.Success);
        Assert.Equal(0, aliases.Count);

        aliases.Apply(result);

        Assert.Equal(1, aliases.Count);
        Assert.True(aliases.TryGet(Alias(1), out EntityKey key));
        Assert.Equal(KeyOne, key);
    }

    [Fact]
    public void FailedDecode_DoesNotChangeAliasTable()
    {
        var aliases = new SnapshotAliasTable();
        byte[] valid = Encode(Header(), [Spawn(1, KeyOne)]);
        byte[] truncated = valid[..^1];

        _ = Decode(truncated, aliases);

        Assert.Equal(0, aliases.Count);
    }

    [Fact]
    public void SpawnMissingRequiredComponent_IsRejected()
    {
        byte[] components = ComponentSet((SnapshotComponentId.Position, [1]));
        SnapshotCodecOptions permissive = new(
            SnapshotCodec.MaxSnapshotBytes,
            SnapshotCodecOptions.MaxEntitiesPerSectionDefault,
            SnapshotCodecOptions.MaxComponentsPerEntityDefault,
            new NoRequirementsPolicy());
        byte[] payload = Encode(Header(), [Spawn(1, KeyOne, components: components)], options: permissive);

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.SpawnMissingRequiredComponent, result.Error?.Code);
    }

    [Fact]
    public void Write_RejectsSpawnMissingRequiredComponent()
    {
        EntitySpawnSnapshot spawn = Spawn(
            1,
            KeyOne,
            components: ComponentSet((SnapshotComponentId.Position, [1])));

        Assert.Throws<ArgumentException>(() => Encode(Header(), [spawn]));
    }

    [Fact]
    public void Write_RejectsDuplicateSpawnAlias()
    {
        Assert.Throws<ArgumentException>(() => Encode(Header(), [Spawn(1, KeyOne), Spawn(1, KeyTwo)]));
    }

    [Fact]
    public void Write_RejectsUpdateComponentOutsideMask()
    {
        EntityUpdateSnapshot update = Update(
            1,
            0,
            (SnapshotComponentId.Position, [1]));

        Assert.Throws<ArgumentException>(() => Encode(Header(), updates: [update]));
    }

    [Fact]
    public void Write_RejectsUnknownFlags()
    {
        Assert.Throws<ArgumentException>(() => Encode(Header(flags: (SnapshotFlags)0x80)));
    }

    [Fact]
    public void Write_RejectsOversizeSnapshot()
    {
        var options = new SnapshotCodecOptions(
            40,
            SnapshotCodecOptions.MaxEntitiesPerSectionDefault,
            SnapshotCodecOptions.MaxComponentsPerEntityDefault,
            SnapshotSpawnPolicy.Default);

        Assert.Throws<ArgumentException>(() => Encode(Header(), [Spawn(1, KeyOne)], options: options));
    }

    [Fact]
    public void DuplicateAliasEntry_IsRejected()
    {
        byte[] payload = new SnapshotWireBuilder()
            .Alias(1, KeyOne)
            .Alias(1, KeyTwo)
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.DuplicateAlias, result.Error?.Code);
    }

    [Fact]
    public void DuplicateSpawn_IsRejected()
    {
        byte[] payload = new SnapshotWireBuilder()
            .Alias(1, KeyOne)
            .Spawn(1, (byte)EntityKind.Player, ComponentsFor(EntityKind.Player))
            .Spawn(1, (byte)EntityKind.Player, ComponentsFor(EntityKind.Player))
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.DuplicateEntity, result.Error?.Code);
    }

    [Fact]
    public void DuplicateUpdate_IsRejected()
    {
        byte[] payload = new SnapshotWireBuilder()
            .Update(1, 0, [])
            .Update(1, 0, [])
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.DuplicateEntity, result.Error?.Code);
    }

    [Fact]
    public void ComponentMaskMismatch_IsRejected()
    {
        byte[] payload = new SnapshotWireBuilder()
            .Update(1, 0, ComponentSet((SnapshotComponentId.Position, [1])))
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.ComponentMaskMismatch, result.Error?.Code);
    }

    [Fact]
    public void UnknownKind_IsRejected()
    {
        byte[] payload = new SnapshotWireBuilder()
            .Alias(1, KeyOne)
            .Spawn(1, 200, ComponentsFor(EntityKind.Player))
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.UnknownKind, result.Error?.Code);
    }

    [Fact]
    public void UnknownFlags_AreRejected()
    {
        byte[] payload = new SnapshotWireBuilder().Build(Header(flags: (SnapshotFlags)0x80));

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.UnknownFlags, result.Error?.Code);
    }

    [Fact]
    public void TrailingBytes_AreRejected()
    {
        byte[] payload = Encode(Header());
        Array.Resize(ref payload, payload.Length + 1);

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.TrailingBytes, result.Error?.Code);
    }

    [Fact]
    public void OversizeSnapshot_IsRejectedBeforeParsing()
    {
        var payload = new ReadOnlySequence<byte>(new byte[SnapshotCodec.MaxSnapshotBytes + 1]);

        SnapshotReadResult result = SnapshotCodec.Read(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.OversizeSnapshot, result.Error?.Code);
    }

    [Fact]
    public void TruncatedHeader_IsRejected()
    {
        SnapshotReadResult result = Decode(new byte[SnapshotCodec.HeaderSize - 1]);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.TruncatedHeader, result.Error?.Code);
    }

    [Fact]
    public void EveryTruncation_IsRejectedWithoutThrowing()
    {
        byte[] payload = Encode(
            Header(),
            [Spawn(1, KeyOne)],
            [Update(3, SnapshotComponentId.Mask(SnapshotComponentId.Position), (SnapshotComponentId.Position, [1]))],
            [Despawn(4)]);

        for (int length = 0; length < payload.Length; length++)
        {
            SnapshotReadResult result = Decode(payload.AsSpan(0, length));
            Assert.False(result.Success);
            Assert.NotNull(result.Error);
        }
    }
}
