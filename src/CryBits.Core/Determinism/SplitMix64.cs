namespace CryBits.Core.Determinism;

/// <summary>
/// The SplitMix64 generator: a small, fixed-period mixer used to seed larger generators.
/// </summary>
/// <remarks>
/// <para>
/// Callers use this type only to expand a single seed into well-distributed words, typically when
/// seeding <see cref="DeterministicRandom"/>. SplitMix64 is not used directly by systems.
/// </para>
/// <para>
/// The generator advances in place, so the type is a mutable value type: copying an instance copies
/// its position in the sequence, and the two copies then produce identical output. All arithmetic is
/// unsigned 64-bit and therefore identical on every platform.
/// </para>
/// </remarks>
public struct SplitMix64
{
    /// <summary>The reference SplitMix64 additive constant.</summary>
    private const ulong Gamma = 0x9E3779B97F4A7C15UL;

    /// <summary>The reference SplitMix64 first mixing multiplier.</summary>
    private const ulong MixA = 0xBF58476D1CE4E5B9UL;

    /// <summary>The reference SplitMix64 second mixing multiplier.</summary>
    private const ulong MixB = 0x94D049BB133111EBUL;

    private ulong _state;

    /// <summary>Initializes a generator at the given position in the SplitMix64 sequence.</summary>
    /// <param name="seed">The initial internal state. Any value is valid.</param>
    public SplitMix64(ulong seed)
    {
        _state = seed;
    }

    /// <summary>Produces the next 64-bit value and advances the generator.</summary>
    /// <returns>A uniformly distributed 64-bit value.</returns>
    public ulong NextUInt64()
    {
        unchecked
        {
            _state += Gamma;
            var z = _state;
            z = (z ^ (z >> 30)) * MixA;
            z = (z ^ (z >> 27)) * MixB;
            return z ^ (z >> 31);
        }
    }

    /// <summary>Produces the next 32-bit value and advances the generator.</summary>
    /// <returns>The high 32 bits of the next 64-bit output, which is the better-distributed half.</returns>
    public uint NextUInt32() => (uint)(NextUInt64() >> 32);
}
