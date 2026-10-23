using System.Buffers.Binary;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Core.Determinism;

/// <summary>
/// Derives stable 64-bit seeds from simulation coordinates and named streams.
/// </summary>
/// <remarks>
/// <para>
/// Derivation uses only the raw bytes of <see cref="ZoneId"/> (written in the fixed little-endian
/// GUID layout), the tick value, and the numeric stream id. It never uses <c>GetHashCode()</c>,
/// object identity, the wall clock, or process-local state, so the same inputs produce the same seed
/// on every platform and in every process.
/// </para>
/// <para>
/// All mixing is 64-bit unsigned arithmetic through <see cref="SplitMix64"/>; the result is a seed
/// for <see cref="DeterministicRandom.Create"/>.
/// </para>
/// </remarks>
public static class DeterministicSeed
{
    /// <summary>Separates the externally seeded derivation domain from the per-tick derivation domain.</summary>
    private const ulong WorldDomain = 0xA0761D6478BD642FUL;

    /// <summary>Derives the seed for one named stream of one zone at one tick.</summary>
    /// <param name="worldSeed">The world seed. Must be constant for the lifetime of a world.</param>
    /// <param name="zone">The zone the simulation tick belongs to.</param>
    /// <param name="tick">The tick being simulated.</param>
    /// <param name="stream">The stream identifier, for example <see cref="RandomStream.Loot"/>.</param>
    /// <returns>A 64-bit seed that is stable across processes and platforms.</returns>
    /// <remarks>
    /// The zone contributes all 16 GUID bytes, split into two little-endian 64-bit words, so two zones
    /// that differ only in a late byte still produce unrelated seeds.
    /// </remarks>
    public static ulong Derive(ulong worldSeed, ZoneId zone, Tick tick, uint stream)
    {
        Span<byte> zoneBytes = stackalloc byte[16];
        _ = zone.Value.TryWriteBytes(zoneBytes, bigEndian: false, out _);

        var zoneLow = BinaryPrimitives.ReadUInt64LittleEndian(zoneBytes);
        var zoneHigh = BinaryPrimitives.ReadUInt64LittleEndian(zoneBytes[8..]);

        var seed = Mix(worldSeed ^ WorldDomain, zoneLow);
        seed = Mix(seed, zoneHigh);
        seed = Mix(seed, unchecked((ulong)tick.Value));
        return Mix(seed, stream);
    }

    /// <summary>Derives the seed for one named stream outside a zone tick.</summary>
    /// <param name="worldSeed">The world seed. Must be constant for the lifetime of a world.</param>
    /// <param name="stream">The stream identifier, for example <see cref="RandomStream.Content"/>.</param>
    /// <returns>A 64-bit seed that is stable across processes and platforms.</returns>
    /// <remarks>
    /// Used by host setup, content generation, and other work that is not bound to a zone or a tick.
    /// The result is deliberately unrelated to <see cref="Derive(ulong, ZoneId, Tick, uint)"/> for the
    /// same world seed and stream id.
    /// </remarks>
    public static ulong Derive(ulong worldSeed, uint stream) => Mix(worldSeed ^ WorldDomain, stream);

    /// <summary>Folds one more value into the seed using SplitMix64.</summary>
    private static ulong Mix(ulong accumulator, ulong value)
    {
        var mixer = new SplitMix64(accumulator ^ value);
        return mixer.NextUInt64();
    }
}
