namespace CryBits.Simulation.Contracts.Components;

/// <summary>
/// The pace an entity moves at.
/// </summary>
/// <remarks>
/// The zero value is <see cref="Walk"/> so that a default component describes the slowest, safest
/// movement instead of an invalid mode.
/// </remarks>
public enum MovementMode
{
    /// <summary>The entity moves at the walking speed.</summary>
    Walk = 0,

    /// <summary>The entity moves at the running speed.</summary>
    Run = 1,
}
