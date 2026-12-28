using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Core.Determinism;

/// <summary>
/// The stable numeric identifiers of the simulation random streams.
/// </summary>
/// <remarks>
/// <para>
/// Each subsystem draws from its own named stream so that consuming a random number in one system
/// cannot shift the sequence observed by another. The identifiers are part of the replay format and
/// must never be renumbered.
/// </para>
/// <para>
/// Streams are combined with a world seed, a zone, and a tick by <see cref="DeterministicSeed"/> to
/// produce a per-tick seed, and independent child streams can be created with
/// <see cref="DeterministicRandom.Fork"/>.
/// </para>
/// </remarks>
public static class RandomStream
{
    /// <summary>Loot rolls, drop tables, and container contents.</summary>
    public const uint Loot = 1;

    /// <summary>AI decisions, wandering, and target selection.</summary>
    public const uint Ai = 2;

    /// <summary>Spawn placement and respawn timing.</summary>
    public const uint Spawn = 3;

    /// <summary>Combat rolls such as hit, critical, and damage variance.</summary>
    public const uint Combat = 4;

    /// <summary>Weather selection and ambience.</summary>
    public const uint Weather = 5;

    /// <summary>Party and group formation decisions.</summary>
    public const uint Party = 6;

    /// <summary>Trade and vendor stock rolls.</summary>
    public const uint Trade = 7;

    /// <summary>Chat-driven flavor such as emotes and random lines.</summary>
    public const uint Chat = 8;

    /// <summary>Content generation and editor-time procedural placement.</summary>
    public const uint Content = 9;

    /// <summary>Effect chance rolls, formula randomness and random variable operations.</summary>
    public const uint Effects = 10;

    /// <summary>Deterministic identities of persistent ground areas.</summary>
    public const uint Area = 11;
}
