using System.Numerics;

namespace CryBits.Core.Determinism;

/// <summary>
/// The authoritative simulation random number generator (xoshiro256**).
/// </summary>
/// <remarks>
/// <para>
/// One generator instance backs one named stream for one zone at one tick. Systems never share a
/// generator: they derive a seed with <see cref="DeterministicSeed"/> and call
/// <see cref="Create"/>, or fork an independent child stream with <see cref="Fork"/>.
/// </para>
/// <para>
/// The generator advances in place, so the type is a mutable value type. Pass it by
/// <see langword="ref"/>, keep it in a mutable local, or store it in a mutable field. A copy made for a
/// <see langword="readonly"/> field, a by-value property getter, or a by-value parameter advances only
/// that copy, so the caller's stream silently repeats the draw it already produced. Copying is
/// deliberate and well defined: a copy starts at the same position, which is useful for speculative
/// work that must not disturb the parent, but the two copies never share progress.
/// </para>
/// <para>
/// The type never touches <see cref="Random"/>, the wall clock, or object hash codes, so a
/// given seed produces the same sequence on every operating system and runtime.
/// </para>
/// </remarks>
public struct DeterministicRandom
{
    /// <summary>Salt applied to a forked stream id so fork domains do not overlap.</summary>
    private const ulong ForkSalt = 0xD1B54A32D192ED03UL;

    private ulong _s0;
    private ulong _s1;
    private ulong _s2;
    private ulong _s3;

    private DeterministicRandom(ulong s0, ulong s1, ulong s2, ulong s3)
    {
        _s0 = s0;
        _s1 = s1;
        _s2 = s2;
        _s3 = s3;
    }

    /// <summary>Creates a generator from a single seed.</summary>
    /// <param name="seed">The seed, usually obtained from <see cref="DeterministicSeed"/>.</param>
    /// <returns>A generator positioned at the start of the sequence for <paramref name="seed"/>.</returns>
    /// <remarks>The four state words are filled with consecutive <see cref="SplitMix64"/> outputs.</remarks>
    public static DeterministicRandom Create(ulong seed)
    {
        var mixer = new SplitMix64(seed);
        return FromMixer(ref mixer);
    }

    /// <summary>Derives an independent child generator without advancing this generator.</summary>
    /// <param name="streamId">A stable numeric stream identifier, for example <see cref="RandomStream.Loot"/>.</param>
    /// <returns>A generator whose sequence is independent of this generator and of other stream ids.</returns>
    /// <remarks>
    /// Forking is a pure operation: the parent's position is unchanged, so the same fork can be taken
    /// twice and will produce the same child sequence.
    /// </remarks>
    public readonly DeterministicRandom Fork(ulong streamId)
    {
        var fingerprint =
            _s0
            ^ BitOperations.RotateLeft(_s1, 13)
            ^ BitOperations.RotateLeft(_s2, 29)
            ^ BitOperations.RotateLeft(_s3, 47);

        var mixer = new SplitMix64(fingerprint ^ unchecked(streamId * ForkSalt));
        return FromMixer(ref mixer);
    }

    /// <summary>Produces the next 64-bit value and advances the generator.</summary>
    /// <returns>A uniformly distributed 64-bit value.</returns>
    public ulong NextUInt64()
    {
        unchecked
        {
            var result = BitOperations.RotateLeft(_s1 * 5, 7) * 9;
            var t = _s1 << 17;

            _s2 ^= _s0;
            _s3 ^= _s1;
            _s1 ^= _s2;
            _s0 ^= _s3;
            _s2 ^= t;
            _s3 = BitOperations.RotateLeft(_s3, 45);

            return result;
        }
    }

    /// <summary>Produces the next 32-bit value and advances the generator.</summary>
    /// <returns>The high 32 bits of the next 64-bit output, which is the better-distributed half.</returns>
    public uint NextUInt32() => (uint)(NextUInt64() >> 32);

    /// <summary>Produces an unbiased value in the range <c>[0, maxExclusive)</c>.</summary>
    /// <param name="maxExclusive">The exclusive upper bound. Must be greater than zero.</param>
    /// <returns>A value in <c>[0, <paramref name="maxExclusive"/>)</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxExclusive"/> is not positive.</exception>
    /// <remarks>
    /// Uses rejection sampling so every value in the range is equally likely. A rejection consumes an
    /// additional draw, which is itself deterministic.
    /// </remarks>
    public int NextInt32(int maxExclusive)
    {
        if (maxExclusive <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxExclusive),
                maxExclusive,
                "The exclusive upper bound must be positive."
            );
        }
        unchecked
        {
            var bound = (uint)maxExclusive;
            var threshold = (0u - bound) % bound;

            while (true)
            {
                var candidate = NextUInt32();
                if (candidate >= threshold)
                {
                    return (int)(candidate % bound);
                }
            }
        }
    }

    /// <summary>Produces an unbiased value in the range <c>[minInclusive, maxExclusive)</c>.</summary>
    /// <param name="minInclusive">The inclusive lower bound.</param>
    /// <param name="maxExclusive">The exclusive upper bound. Must be greater than <paramref name="minInclusive"/>.</param>
    /// <returns>A value in <c>[<paramref name="minInclusive"/>, <paramref name="maxExclusive"/>)</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="maxExclusive"/> is not greater than <paramref name="minInclusive"/>.
    /// </exception>
    /// <remarks>
    /// Uses rejection sampling over the full unsigned width of the range, so a range spanning the
    /// entire <see cref="long"/> domain does not overflow.
    /// </remarks>
    public long NextInt64(long minInclusive, long maxExclusive)
    {
        if (maxExclusive <= minInclusive)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxExclusive),
                maxExclusive,
                "The exclusive upper bound must be greater than the inclusive lower bound."
            );
        }
        unchecked
        {
            var range = (ulong)(maxExclusive - minInclusive);
            var threshold = (0UL - range) % range;

            ulong candidate;
            do
            {
                candidate = NextUInt64();
            } while (candidate < threshold);

            return (long)((ulong)minInclusive + (candidate % range));
        }
    }

    /// <summary>Produces a boolean that is <see langword="true"/> with the requested probability.</summary>
    /// <param name="numerator">The number of favorable outcomes. Must be in <c>[0, denominator]</c>.</param>
    /// <param name="denominator">The total number of outcomes. Must be positive.</param>
    /// <returns>
    /// <see langword="true"/> with probability <paramref name="numerator"/> / <paramref name="denominator"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="denominator"/> is not positive, or <paramref name="numerator"/> is outside
    /// <c>[0, <paramref name="denominator"/>]</c>.
    /// </exception>
    /// <remarks>
    /// Calls <see cref="NextInt32"/> exactly once, so it makes exactly one range request whatever the
    /// outcome, including the certain outcomes 0 and <paramref name="denominator"/>. That one request may
    /// consume several 32-bit outputs through rejection sampling, but the number consumed depends only on
    /// the generator state and <paramref name="denominator"/>, never on the returned value, so the stream
    /// position after the call is outcome-independent.
    /// </remarks>
    public bool NextBool(int numerator, int denominator)
    {
        if (denominator <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(denominator),
                denominator,
                "The denominator must be positive."
            );
        }

        if (numerator < 0 || numerator > denominator)
        {
            throw new ArgumentOutOfRangeException(
                nameof(numerator),
                numerator,
                "The numerator must be between zero and the denominator."
            );
        }

        return NextInt32(denominator) < numerator;
    }

    /// <summary>Captures the current position in the stream for replay.</summary>
    /// <returns>The four state words, with no hidden mutable state.</returns>
    public readonly DeterministicRandomState Capture() => new(_s0, _s1, _s2, _s3);

    /// <summary>Restores a previously captured position.</summary>
    /// <param name="state">The state to restore. Its four words must not all be zero.</param>
    /// <exception cref="ArgumentException"><paramref name="state"/> is the invalid all-zero state.</exception>
    /// <remarks>Restoring is how a replay resumes a stream mid-tick without replaying earlier draws.</remarks>
    public void Restore(DeterministicRandomState state)
    {
        if (state.IsZero)
        {
            throw new ArgumentException("A deterministic random state must not be all zero.", nameof(state));
        }

        _s0 = state.S0;
        _s1 = state.S1;
        _s2 = state.S2;
        _s3 = state.S3;
    }

    /// <summary>Fills a fresh generator from the next four mixer outputs.</summary>
    private static DeterministicRandom FromMixer(ref SplitMix64 mixer)
    {
        var s0 = mixer.NextUInt64();
        var s1 = mixer.NextUInt64();
        var s2 = mixer.NextUInt64();
        var s3 = mixer.NextUInt64();

        // xoshiro256** is degenerate on the all-zero state. The probability is negligible, but a
        // fixed seed must never be able to produce a generator that only ever emits zeros.
        if ((s0 | s1 | s2 | s3) == 0)
        {
            s0 = ForkSalt;
        }

        return new DeterministicRandom(s0, s1, s2, s3);
    }
}
