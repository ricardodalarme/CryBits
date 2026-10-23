namespace CryBits.Simulation.Movement.Paths;

/// <summary>
/// The reason a path search produced no usable path.
/// </summary>
/// <remarks>
/// The zero value is <see cref="None"/> so a successful result carries a meaningful default. The
/// enum is stable and ordered; it is part of the pathfinding contract.
/// </remarks>
public enum PathFailureReason
{
    /// <summary>The search succeeded.</summary>
    None = 0,

    /// <summary>No walkable route connects the start and the goal.</summary>
    Unreachable = 1,

    /// <summary>The start or the goal is outside the map bounds.</summary>
    OutOfBounds = 2,

    /// <summary>The start tile is blocked.</summary>
    StartBlocked = 3,

    /// <summary>The goal tile is blocked. No partial path is returned.</summary>
    GoalBlocked = 4,

    /// <summary>The search discovered <c>maxNodes</c> tiles without finding the goal.</summary>
    NodeLimit = 5,
}
