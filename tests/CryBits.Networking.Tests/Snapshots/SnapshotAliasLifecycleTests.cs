using CryBits.Contracts.Common;
using System.Buffers;
using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;
using static CryBits.Networking.Tests.Snapshots.SnapshotTestData;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>
/// Replica alias-table lifecycle: despawns remove bindings, aliases are reusable
/// after a despawn, and the table only changes when an applied snapshot is
/// committed.
/// </summary>
public sealed class SnapshotAliasLifecycleTests
{
    [Fact]
    public void Despawn_RemovesTheBinding()
    {
        var aliases = new SnapshotAliasTable();
        Commit(aliases, Encode(Header(sequence: 2, baseline: 1), [Spawn(1, KeyOne)]));
        Assert.Equal(1, aliases.Count);

        SnapshotReadResult despawn = Decode(
            Encode(Header(sequence: 3, baseline: 2), despawns: [Despawn(1)]),
            aliases);

        Assert.True(despawn.Success);
        Apply(aliases, despawn);

        Assert.Equal(0, aliases.Count);
        Assert.False(aliases.TryGet(Alias(1), out _));
    }

    [Fact]
    public void DespawnThenSpawnSameAliasSameKey_IsAccepted()
    {
        var aliases = new SnapshotAliasTable();
        Commit(aliases, Encode(Header(sequence: 2, baseline: 1), [Spawn(1, KeyOne)]));
        Commit(aliases, Encode(Header(sequence: 3, baseline: 2), despawns: [Despawn(1)]));
        Assert.Equal(0, aliases.Count);

        SnapshotReadResult respawn = Decode(
            Encode(Header(sequence: 4, baseline: 3), [Spawn(1, KeyOne)]),
            aliases);

        Assert.True(respawn.Success);
        Apply(aliases, respawn);
        Assert.Equal(1, aliases.Count);
        Assert.True(aliases.TryGet(Alias(1), out EntityKey key));
        Assert.Equal(KeyOne, key);
    }

    [Fact]
    public void DespawnThenSpawnSameAliasDifferentKey_IsAccepted()
    {
        var aliases = new SnapshotAliasTable();
        Commit(aliases, Encode(Header(sequence: 2, baseline: 1), [Spawn(1, KeyOne)]));
        Commit(aliases, Encode(Header(sequence: 3, baseline: 2), despawns: [Despawn(1)]));

        SnapshotReadResult respawn = Decode(
            Encode(Header(sequence: 4, baseline: 3), [Spawn(1, KeyTwo)]),
            aliases);

        Assert.True(respawn.Success);
        Apply(aliases, respawn);
        Assert.True(aliases.TryGet(Alias(1), out EntityKey key));
        Assert.Equal(KeyTwo, key);
    }

    [Fact]
    public void Spawn_RebindingKnownAliasWithoutDespawn_IsRejected()
    {
        var aliases = new SnapshotAliasTable();
        aliases.Set(Alias(1), KeyOne);

        SnapshotReadResult result = Decode(
            Encode(Header(), [Spawn(1, KeyTwo)]),
            aliases);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.DuplicateAlias, result.Error?.Code);
        Assert.Equal(1, aliases.Count);
        Assert.True(aliases.TryGet(Alias(1), out EntityKey key));
        Assert.Equal(KeyOne, key);
    }

    [Fact]
    public void Apply_RebindingLiveAliasWithoutDespawn_IsRejected()
    {
        var aliases = new SnapshotAliasTable();
        aliases.Set(Alias(1), KeyOne);
        var snapshot = new SnapshotReadResult(
            true,
            Header(),
            [Spawn(1, KeyTwo)],
            Array.Empty<EntityUpdateSnapshot>(),
            Array.Empty<EntityDespawnSnapshot>(),
            null);

        Assert.Throws<ArgumentException>(() => aliases.Apply(snapshot));
        Assert.Equal(1, aliases.Count);
    }

    [Fact]
    public void Apply_RejectedRebind_LeavesThePriorTableIntact()
    {
        var aliases = new SnapshotAliasTable();
        aliases.Set(Alias(1), KeyOne);
        aliases.Set(Alias(2), KeyTwo);
        var snapshot = new SnapshotReadResult(
            true,
            Header(),
            [Spawn(1, KeyThree)],
            Array.Empty<EntityUpdateSnapshot>(),
            [Despawn(2)],
            null);

        Assert.Throws<ArgumentException>(() => aliases.Apply(snapshot));

        Assert.Equal(2, aliases.Count);
        Assert.True(aliases.TryGet(Alias(1), out EntityKey first));
        Assert.Equal(KeyOne, first);
        Assert.True(aliases.TryGet(Alias(2), out EntityKey second));
        Assert.Equal(KeyTwo, second);
    }

    [Fact]
    public void KeyframeDecode_ReusesAnAliasBoundToAnotherKey()
    {
        var aliases = new SnapshotAliasTable();
        aliases.Set(Alias(1), KeyTwo);

        SnapshotReadResult result = Decode(
            Encode(Header(sequence: 41, baseline: 0, flags: SnapshotFlags.Keyframe), [Spawn(1, KeyOne)]),
            aliases);

        Assert.True(result.Success, result.Error?.ToString());
        Assert.Equal(KeyOne, Assert.Single(result.Spawns).Key);

        // Decoding stays side-effect free even for an authoritative keyframe.
        Assert.Equal(1, aliases.Count);
        Assert.True(aliases.TryGet(Alias(1), out EntityKey key));
        Assert.Equal(KeyTwo, key);
    }

    [Fact]
    public void KeyframeApply_ReplacesStaleBindingsAndDropsAliasesAbsentFromIt()
    {
        var aliases = new SnapshotAliasTable();
        aliases.Set(Alias(1), KeyOne);
        aliases.Set(Alias(5), KeyThree);
        SnapshotReadResult keyframe = Decode(
            Encode(Header(sequence: 41, baseline: 0, flags: SnapshotFlags.Keyframe), [Spawn(1, KeyTwo)]));

        Assert.True(keyframe.Success);
        aliases.Apply(keyframe);

        Assert.Equal(1, aliases.Count);
        Assert.True(aliases.TryGet(Alias(1), out EntityKey key));
        Assert.Equal(KeyTwo, key);
        Assert.False(aliases.TryGet(Alias(5), out _));
    }

    [Fact]
    public void Apply_RejectsAFailedDecode()
    {
        var aliases = new SnapshotAliasTable();
        SnapshotReadResult failed = Decode([1, 2, 3]);

        Assert.False(failed.Success);
        Assert.Throws<ArgumentException>(() => aliases.Apply(failed));
    }

    [Fact]
    public void SupersededSnapshot_DoesNotMutateAliases()
    {
        var aliases = new SnapshotAliasTable();
        var tracker = new SnapshotBaselineTracker(baselineSequence: 10);
        SnapshotHeader header = Header(sequence: 10, baseline: 9);
        SnapshotReadResult decoded = SnapshotCodec.Read(
            new ReadOnlySequence<byte>(Encode(header, [Spawn(1, KeyOne)])),
            aliases);

        Assert.True(decoded.Success);
        Assert.True(tracker.Apply(decoded.Header).Superseded);
        Assert.Equal(0, aliases.Count);

        SnapshotApplyResult applied = tracker.Apply(Header(sequence: 11, baseline: 10));
        Assert.True(applied.Applied);
        Assert.Equal(0, aliases.Count);
    }

    [Fact]
    public void DecodeAloneNeverMutatesTheTable()
    {
        var aliases = new SnapshotAliasTable();

        SnapshotReadResult result = Decode(Encode(Header(), [Spawn(1, KeyOne)]), aliases);

        Assert.True(result.Success);
        Assert.Equal(0, aliases.Count);
    }

    [Fact]
    public void Write_RejectsAliasInSpawnAndDespawn()
    {
        Assert.Throws<ArgumentException>(() =>
            Encode(Header(), [Spawn(1, KeyOne)], despawns: [Despawn(1)]));
    }

    [Fact]
    public void Write_RejectsAliasInSpawnAndUpdate()
    {
        Assert.Throws<ArgumentException>(() =>
            Encode(
                Header(),
                [Spawn(1, KeyOne)],
                [Update(1, SnapshotComponentId.Mask(CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>()), (CryBits.Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<CryBits.Gameplay.Shared.Vitals.VitalPools>(), [1]))]));
    }

    [Fact]
    public void Read_RejectsAliasInSpawnAndDespawn()
    {
        byte[] payload = new SnapshotWireBuilder()
            .Alias(1, KeyOne)
            .Spawn(1, (byte)EntityKind.Player, ComponentsFor(EntityKind.Player))
            .Despawn(1)
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.ConflictingAlias, result.Error?.Code);
    }

    [Fact]
    public void Read_RejectsAliasInSpawnAndUpdate()
    {
        byte[] payload = new SnapshotWireBuilder()
            .Alias(1, KeyOne)
            .Spawn(1, (byte)EntityKind.Player, ComponentsFor(EntityKind.Player))
            .Update(1, 0, [])
            .Build(Header());

        SnapshotReadResult result = Decode(payload);

        Assert.False(result.Success);
        Assert.Equal(SnapshotErrorCode.ConflictingAlias, result.Error?.Code);
    }

    private static void Commit(SnapshotAliasTable aliases, byte[] payload)
    {
        Apply(aliases, Decode(payload, aliases));
    }

    private static void Apply(SnapshotAliasTable aliases, SnapshotReadResult snapshot)
    {
        Assert.True(snapshot.Success, snapshot.Error?.ToString());
        aliases.Apply(snapshot);
    }
}
