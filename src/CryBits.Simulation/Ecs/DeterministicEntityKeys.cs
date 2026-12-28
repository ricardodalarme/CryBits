using System.Buffers.Binary;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Ecs;

/// <summary>
/// Derives the authoritative entity keys of spawn-created entities.
/// </summary>
/// <remarks>
/// <para>
/// ADR-013 forbids <see cref="EntityKey.New"/> inside a tick because a UUIDv7 embeds wall-clock time and
/// process randomness. Every simulation-created entity instead receives a key derived from
/// <c>(WorldSeed, ZoneId, Tick, domain, spawn index)</c>, so two hosts replaying the same tick create
/// exactly the same identity.
/// </para>
/// <para>
/// The derivation reuses <see cref="DeterministicSeed.Derive(ulong, ZoneId, Tick, uint)"/> with the named
/// <see cref="RandomStream"/> of the spawn domain and expands it with <see cref="SplitMix64"/>. The
/// resulting 16 bytes are stamped with the UUID version and variant nibbles before they become a
/// <see cref="Guid"/>, which guarantees a non-empty key and makes a derived identity recognizable in
/// diagnostics.
/// </para>
/// <para>
/// The type is pure and allocation free. It keeps no state and never consults the clock, the process, or
/// the operating system.
/// </para>
/// </remarks>
public static class DeterministicEntityKeys
{
    /// <summary>The spawn-stream domain used for non-player character spawn slots.</summary>
    public const uint NpcDomain = RandomStream.Spawn;

    /// <summary>The loot-stream domain used for ground-item spawns.</summary>
    public const uint GroundItemDomain = RandomStream.Loot;

    /// <summary>The area-stream domain used for persistent ground-area spawns.</summary>
    public const uint AreaDomain = RandomStream.Area;

    /// <summary>The domain used for summon spawns, distinct from placed NPCs, areas and ground items.</summary>
    public const uint SummonDomain = 12;

    /// <summary>Derives the key of one persistent ground area.</summary>
    /// <param name="worldSeed">The world seed of the zone.</param>
    /// <param name="zone">The zone the entity is created in.</param>
    /// <param name="tick">The tick that creates the entity.</param>
    /// <param name="spawnIndex">The zero-based area created in that tick.</param>
    /// <returns>A non-empty, deterministic key.</returns>
    public static EntityKey ForArea(ulong worldSeed, ZoneId zone, Tick tick, int spawnIndex) =>
        Derive(worldSeed, zone, tick, AreaDomain, spawnIndex);

    /// <summary>Derives the key of one summoned creature.</summary>
    /// <param name="worldSeed">The world seed of the zone.</param>
    /// <param name="zone">The zone the entity is created in.</param>
    /// <param name="tick">The tick that creates the entity.</param>
    /// <param name="spawnIndex">The zero-based summon created in that tick.</param>
    /// <returns>A non-empty, deterministic key.</returns>
    public static EntityKey ForSummon(ulong worldSeed, ZoneId zone, Tick tick, int spawnIndex) =>
        Derive(worldSeed, zone, tick, SummonDomain, spawnIndex);

    /// <summary>Derives the key of one NPC spawn slot.</summary>
    /// <param name="worldSeed">The world seed of the zone.</param>
    /// <param name="zone">The zone the entity is created in.</param>
    /// <param name="tick">The tick that creates the entity.</param>
    /// <param name="spawnIndex">The deterministic spawn slot index.</param>
    /// <returns>A non-empty, deterministic key.</returns>
    public static EntityKey ForNpcSlot(ulong worldSeed, ZoneId zone, Tick tick, int spawnIndex) =>
        Derive(worldSeed, zone, tick, NpcDomain, spawnIndex);

    /// <summary>Derives the key of one NPC of an authored placement.</summary>
    /// <param name="worldSeed">The world seed of the zone.</param>
    /// <param name="zone">The zone the entity is created in.</param>
    /// <param name="tick">The tick that creates the entity.</param>
    /// <param name="mapOrdinal">The position of the map in the catalog.</param>
    /// <param name="placement">The position of the placement on its map, below 65536.</param>
    /// <param name="slot">Which NPC of the placement, from zero.</param>
    /// <returns>A non-empty, deterministic key.</returns>
    public static EntityKey ForPlacedNpc(
        ulong worldSeed,
        ZoneId zone,
        Tick tick,
        int mapOrdinal,
        int placement,
        int slot
    ) =>
        // The slot has its own bits of the domain, so no number of maps can make two indices meet.
        Derive(worldSeed, zone, tick, NpcDomain | ((uint)slot << 8), unchecked((mapOrdinal * 65536) + placement));

    /// <summary>Derives the key of one ground-item spawn.</summary>
    /// <param name="worldSeed">The world seed of the zone.</param>
    /// <param name="zone">The zone the entity is created in.</param>
    /// <param name="tick">The tick that creates the entity.</param>
    /// <param name="spawnIndex">
    /// The zero-based spawn position of the item among the ground items created in that tick.
    /// </param>
    /// <returns>A non-empty, deterministic key.</returns>
    public static EntityKey ForGroundItem(ulong worldSeed, ZoneId zone, Tick tick, int spawnIndex) =>
        Derive(worldSeed, zone, tick, GroundItemDomain, spawnIndex);

    /// <summary>Derives a non-empty entity key from a world, zone, tick, domain, and index.</summary>
    /// <param name="worldSeed">The world seed of the zone.</param>
    /// <param name="zone">The zone the entity is created in.</param>
    /// <param name="tick">The tick that creates the entity.</param>
    /// <param name="domain">The named stream that separates entity kinds.</param>
    /// <param name="index">The deterministic spawn slot index inside the domain.</param>
    /// <returns>A non-empty, deterministic key.</returns>
    public static EntityKey Derive(ulong worldSeed, ZoneId zone, Tick tick, uint domain, int index)
    {
        var seed = DeterministicSeed.Derive(worldSeed, zone, tick, domain);
        var mixer = new SplitMix64(seed ^ unchecked((uint)index * 0x9E3779B97F4A7C15UL));

        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, mixer.NextUInt64());
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], mixer.NextUInt64());

        // Stamp the UUID version and variant nibbles. Besides making the identity recognizable, this
        // guarantees the key is never Guid.Empty.
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x70);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);

        return new EntityKey(new Guid(bytes));
    }
}
