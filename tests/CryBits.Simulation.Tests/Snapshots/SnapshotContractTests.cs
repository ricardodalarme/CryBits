using System.Reflection;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Contracts.Snapshots;

namespace CryBits.Simulation.Tests.Snapshots;

/// <summary>
/// Verifies the stable snapshot shapes: the header describes how to read a snapshot, and every record
/// preserves the values the protocol will encode.
/// </summary>
public sealed class SnapshotContractTests
{
    private static readonly ZoneId Zone = new(Guid.Parse("018f0000-0000-7000-8000-000000000020"));
    private static readonly EntityKey Key = new(Guid.Parse("018f0000-0000-7000-8000-000000000021"));

    /// <summary>The header keeps the tick, the sequences, the zone, and the flags.</summary>
    [Fact]
    public void Header_preserves_every_field()
    {
        var header = new SnapshotHeader(
            ServerTick: 900_000,
            SnapshotSequence: 17,
            BaselineSequence: 16,
            AckInputSequence: 250,
            Zone,
            SnapshotFlags.HasSocial);

        Assert.Equal(900_000UL, header.ServerTick);
        Assert.Equal(17u, header.SnapshotSequence);
        Assert.Equal(16u, header.BaselineSequence);
        Assert.Equal(250u, header.AckInputSequence);
        Assert.Equal(Zone, header.Zone);
        Assert.Equal(SnapshotFlags.HasSocial, header.Flags);
    }

    /// <summary>Flags combine as independent bits.</summary>
    [Fact]
    public void Header_flags_combine()
    {
        var header = new SnapshotHeader(1, 2, 0, 3, Zone, SnapshotFlags.Keyframe | SnapshotFlags.Fragment);

        Assert.True(header.Flags.HasFlag(SnapshotFlags.Keyframe));
        Assert.True(header.Flags.HasFlag(SnapshotFlags.Fragment));
        Assert.False(header.Flags.HasFlag(SnapshotFlags.HasSocial));
    }

    /// <summary>The flags enum is an opt-in bit set with a zero <see cref="SnapshotFlags.None"/>.</summary>
    [Fact]
    public void Snapshot_flags_are_independent_bits()
    {
        Assert.Equal(0, (byte)SnapshotFlags.None);
        Assert.Equal(0, (byte)(SnapshotFlags.Keyframe & SnapshotFlags.Fragment));
        Assert.Equal(0, (byte)(SnapshotFlags.Keyframe & SnapshotFlags.HasSocial));
        Assert.Equal(0, (byte)(SnapshotFlags.Fragment & SnapshotFlags.HasSocial));
        Assert.NotEqual(SnapshotFlags.None, SnapshotFlags.Keyframe);
        Assert.NotEqual(SnapshotFlags.None, SnapshotFlags.Fragment);
        Assert.NotEqual(SnapshotFlags.None, SnapshotFlags.HasSocial);
        Assert.NotNull(typeof(SnapshotFlags).GetCustomAttribute<FlagsAttribute>());
    }

    /// <summary>A spawn record binds the alias to the durable key and reports the kind.</summary>
    [Fact]
    public void Spawn_snapshot_preserves_alias_key_and_kind()
    {
        var spawn = new EntitySpawnSnapshot(new WireEntityId(12), Key, EntityKind.GroundItem);

        Assert.Equal(new WireEntityId(12), spawn.Id);
        Assert.Equal(Key, spawn.Key);
        Assert.Equal(EntityKind.GroundItem, spawn.Kind);
    }

    /// <summary>A despawn record names only the alias that left.</summary>
    [Fact]
    public void Despawn_snapshot_preserves_the_alias()
    {
        var despawn = new EntityDespawnSnapshot(new WireEntityId(12));

        Assert.Equal(new WireEntityId(12), despawn.Id);
    }

    /// <summary>Both coordinate systems and the facing travel together.</summary>
    [Fact]
    public void Position_snapshot_preserves_both_coordinate_systems()
    {
        var position = new PositionSnapshot(new TilePosition(3, 4), new WorldPosition(96, 128), Direction.Left);

        Assert.Equal(new TilePosition(3, 4), position.Tile);
        Assert.Equal(new WorldPosition(96, 128), position.World);
        Assert.Equal(Direction.Left, position.Facing);
    }

    /// <summary>The current pools and their maximums are replicated together.</summary>
    [Fact]
    public void Vitals_snapshot_preserves_current_and_maximum_pools()
    {
        var vitals = new VitalsSnapshot(Hp: 45, Mp: 7, MaxHp: 100, MaxMp: 30);

        Assert.Equal(45, vitals.Hp);
        Assert.Equal(7, vitals.Mp);
        Assert.Equal(100, vitals.MaxHp);
        Assert.Equal(30, vitals.MaxMp);
    }

    /// <summary>An in-flight step reports its target, direction, pace, and state.</summary>
    [Fact]
    public void Movement_snapshot_preserves_the_step()
    {
        var moving = new MovementSnapshot(new WorldPosition(64, 128), Direction.Down, MovementMode.Run, Moving: true);

        Assert.Equal(new WorldPosition(64, 128), moving.Target);
        Assert.Equal(Direction.Down, moving.Direction);
        Assert.Equal(MovementMode.Run, moving.Mode);
        Assert.True(moving.Moving);
    }

    /// <summary>A keyframe request names the zone and the client's last applied snapshot.</summary>
    [Fact]
    public void Keyframe_request_preserves_zone_and_baseline()
    {
        var request = new KeyframeRequest(Zone, LastSnapshotSequence: 88);

        Assert.Equal(Zone, request.Zone);
        Assert.Equal(88u, request.LastSnapshotSequence);
    }

    /// <summary>A keyframe response names the zone, the new baseline, and the payload.</summary>
    [Fact]
    public void Keyframe_response_preserves_the_payload()
    {
        var payload = new byte[] { 10, 20, 30 };
        var response = new KeyframeResponse(Zone, SnapshotSequence: 89, payload);

        Assert.Equal(Zone, response.Zone);
        Assert.Equal(89u, response.SnapshotSequence);
        Assert.Equal(payload, response.Payload.ToArray());
    }
}
