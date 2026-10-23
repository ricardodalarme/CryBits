using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Simulation.Zones;

/// <summary>
/// The deterministic random streams of one zone.
/// </summary>
/// <remarks>
/// <para>
/// Every draw a zone takes during a tick comes from this surface. A stream is derived from the zone's
/// world seed, the zone identity, the tick, and a stable <see cref="RandomStream"/> identifier, so the
/// same tick of the same zone always produces the same sequence, in every process and on every platform.
/// </para>
/// <para>
/// Systems must call <see cref="For"/> (or <see cref="Seed"/>) instead of <c>Random.Shared</c>, an
/// unseeded <c>System.Random</c>, <c>Guid.NewGuid</c>, or the wall clock. Those consume state a replay
/// cannot reproduce, which silently desynchronises a deterministic simulation.
/// </para>
/// <para>
/// Each named stream is derived independently, so a draw spent by the loot system never shifts the
/// sequence the AI system observes. Within a tick, take one generator per stream and pass it by
/// reference; do not keep a generator across ticks.
/// </para>
/// <para>
/// The value is immutable, allocation-free, and safe to copy. It carries no mutable stream state, so
/// storing it on a zone costs nothing and cannot itself drift.
/// </para>
/// </remarks>
public readonly struct ZoneRandomStreams
{
    /// <summary>Initializes the stream set of one zone.</summary>
    /// <param name="worldSeed">The world seed, constant for the lifetime of the world.</param>
    /// <param name="zone">The zone the streams belong to.</param>
    public ZoneRandomStreams(ulong worldSeed, ZoneId zone)
    {
        WorldSeed = worldSeed;
        Zone = zone;
    }

    /// <summary>The world seed the streams derive from.</summary>
    public ulong WorldSeed { get; }

    /// <summary>The zone the streams belong to.</summary>
    public ZoneId Zone { get; }

    /// <summary>Derives the seed of one stream for one tick.</summary>
    /// <param name="tick">The tick being simulated.</param>
    /// <param name="stream">The stream identifier, for example <see cref="RandomStream.Loot"/>.</param>
    /// <returns>A seed that is stable across processes and platforms.</returns>
    /// <remarks>
    /// Derivation is pure: the same arguments always return the same seed, so a replay can recompute the
    /// seed instead of storing it.
    /// </remarks>
    public ulong Seed(Tick tick, uint stream) => DeterministicSeed.Derive(WorldSeed, Zone, tick, stream);

    /// <summary>Creates the generator of one stream for one tick.</summary>
    /// <param name="tick">The tick being simulated.</param>
    /// <param name="stream">The stream identifier, for example <see cref="RandomStream.Combat"/>.</param>
    /// <returns>A generator positioned at the start of the stream's sequence for <paramref name="tick"/>.</returns>
    /// <remarks>
    /// The generator is a mutable value type. Keep it in a local and pass it by reference; a by-value copy
    /// advances only the copy and would repeat the draws of the original.
    /// </remarks>
    public DeterministicRandom For(Tick tick, uint stream) => DeterministicRandom.Create(Seed(tick, stream));
}
