namespace CryBits.Core.Determinism;

/// <summary>
/// The complete, replayable state of a <see cref="DeterministicRandom"/>.
/// </summary>
/// <remarks>
/// The state is exactly the four xoshiro256** words. It is a plain value with no hidden mutable
/// state, so capturing and restoring it reproduces the stream exactly on every platform.
/// </remarks>
/// <param name="S0">The first state word.</param>
/// <param name="S1">The second state word.</param>
/// <param name="S2">The third state word.</param>
/// <param name="S3">The fourth state word.</param>
public readonly record struct DeterministicRandomState(ulong S0, ulong S1, ulong S2, ulong S3)
{
    /// <summary>Returns <see langword="true"/> when the four words are all zero.</summary>
    /// <remarks>xoshiro256** requires a non-zero state; an all-zero state would emit zeros forever.</remarks>
    public bool IsZero => (S0 | S1 | S2 | S3) == 0;
}
