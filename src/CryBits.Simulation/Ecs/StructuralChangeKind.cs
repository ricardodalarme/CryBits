namespace CryBits.Simulation.Ecs;

/// <summary>
/// The kind of structural change applied to the entity set or to component membership.
/// </summary>
public enum StructuralChangeKind : byte
{
    /// <summary>An entity was created.</summary>
    Spawned = 0,

    /// <summary>An entity was destroyed and its slot invalidated.</summary>
    Despawned = 1,

    /// <summary>A component was added to an entity.</summary>
    ComponentAdded = 2,

    /// <summary>A component was removed from an entity.</summary>
    ComponentRemoved = 3,
}
