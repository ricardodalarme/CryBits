using CryBits.Core.Math;

namespace CryBits.Simulation.Movement.Free;

/// <summary>What a move ran into.</summary>
[Flags]
public enum MoveHits
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>A wall stopped horizontal movement.</summary>
    X = 1,

    /// <summary>A wall stopped vertical movement.</summary>
    Y = 2,

    /// <summary>The body was pushed sideways to get past a corner.</summary>
    Nudged = 4,
}

/// <summary>The outcome of one tick of movement.</summary>
/// <param name="Position">The new centre of the body box.</param>
/// <param name="Hits">What was run into.</param>
public readonly record struct MoveResult(WorldPosition Position, MoveHits Hits);
