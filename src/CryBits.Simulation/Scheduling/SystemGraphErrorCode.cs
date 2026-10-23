namespace CryBits.Simulation.Scheduling;

/// <summary>
/// The stable reason a <see cref="SystemGraph"/> rejected a set of systems.
/// </summary>
/// <remarks>
/// The values are diagnostic categories, not wire data. They are stable so tests and startup logs can
/// assert the class of failure without parsing messages.
/// </remarks>
public enum SystemGraphErrorCode
{
    /// <summary>Two descriptors declare the same system type.</summary>
    DuplicateSystem = 0,

    /// <summary>A declared read or write component type is not registered in the component registry.</summary>
    UnknownComponent = 1,

    /// <summary>An ordering constraint names a type that is not part of the graph.</summary>
    UnknownOrderingTarget = 2,

    /// <summary>An ordering constraint names a system in another phase.</summary>
    CrossPhaseOrdering = 3,

    /// <summary>The ordering constraints of one phase contain a cycle.</summary>
    Cycle = 4,

    /// <summary>Two systems write the same component without an ordering path between them.</summary>
    AmbiguousWriter = 5,
}
