using CryBits.Contracts.Characters;
using CryBits.Contracts.Common;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Vitals;
using System.Buffers;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication;

namespace CryBits.EndToEnd.Tests;

/// <summary>Builds decoded snapshot payloads for the client session tests.</summary>
internal static class SnapshotTestKit
{
    internal static byte[] EmptyKeyframe(Guid zone, uint sequence, ulong tick = 1)
    {
        var writer = new ArrayBufferWriter<byte>();
        SnapshotCodec.Write(
            writer,
            new SnapshotHeader(tick, sequence, 0, 0, new ZoneId(zone), SnapshotFlags.Keyframe),
            [],
            [],
            []);
        return writer.WrittenSpan.ToArray();
    }

    internal static byte[] PlayerKeyframe(
        Guid zone,
        EntityKey key,
        uint wireId,
        uint sequence,
        ulong tick = 1)
    {
        var components = new SnapshotComponentSetWriter();
        var tile = new TilePosition(10, 10);
        var position = new Position(
            new MapId(Guid.Parse("0d0d0d0d-0d0d-0d0d-0d0d-0d0d0d0d0d0d")),
            WorldPosition.FromTile(tile),
            Direction.Down);

        components.WritePosition(position);
        components.WriteMovement(
            new MovementState(0, MovementMode.Walk, 32, false));
        components.WriteVitals(new VitalPools(100, 50, 100, 50));
        components.WriteAppearance(
            new Appearance(new AssetId(Guid.Parse("88888888-8888-8888-8888-888888888888")), 2, 1, 2, 3));
        components.WritePlayerProfile(new PlayerProfile(FixedString64.From("Hero"), default, 0));

        var spawn = new EntitySpawnSnapshot(
            new WireEntityId(wireId),
            key,
            EntityKind.Player,
            components.ToMemory());

        var writer = new ArrayBufferWriter<byte>();
        SnapshotCodec.Write(
            writer,
            new SnapshotHeader(tick, sequence, 0, 0, new ZoneId(zone), SnapshotFlags.Keyframe),
            [spawn],
            [],
            []);
        return writer.WrittenSpan.ToArray();
    }

    internal static byte[] Delta(Guid zone, uint zoneSequence, uint baselineSequence)
    {
        var writer = new ArrayBufferWriter<byte>();
        SnapshotCodec.Write(
            writer,
            new SnapshotHeader(1, zoneSequence, baselineSequence, 0, new ZoneId(zone), SnapshotFlags.None),
            [],
            [],
            []);
        return writer.WrittenSpan.ToArray();
    }

    internal static byte[] KeyframeResponse(Guid zone, uint sequence, byte[] snapshot)
    {
        var writer = new ArrayBufferWriter<byte>();
        KeyframeCodec.WriteResponse(
            writer,
            new KeyframeResponse(new ZoneId(zone), sequence, snapshot));
        return writer.WrittenSpan.ToArray();
    }
}
