namespace CryBits.Simulation.Ecs;

/// <summary>
/// Lifecycle flags of an entity slot.
/// </summary>
[Flags]
public enum EntityFlags : byte
{
    /// <summary>The slot holds no entity.</summary>
    None = 0,

    /// <summary>The slot currently holds a live entity.</summary>
    Alive = 1,

    /// <summary>The entity has been scheduled for destruction at the next safe point.</summary>
    PendingDestroy = 2,
}
