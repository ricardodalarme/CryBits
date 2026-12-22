namespace CryBits.Simulation.Harness.Invariants;

/// <summary>
/// The class of a per-tick harness invariant failure.
/// </summary>
/// <remarks>
/// The codes are stable audit categories, not error numbers: a test asserts on the category and the
/// message rather than on a numeric value, and a reordering of the enum never changes an existing code.
/// </remarks>
public enum InvariantCode
{
    /// <summary>An entity handle is malformed, stale, or not unique in the way the invariant requires.</summary>
    EntityHandle = 0,

    /// <summary>An entity key is empty or shared by two live entities.</summary>
    EntityKey = 1,

    /// <summary>A component references a dead entity.</summary>
    DanglingReference = 2,

    /// <summary>The spatial index disagrees with the authoritative positions or occupancy.</summary>
    SpatialIndex = 3,

    /// <summary>An inventory, equipment, or hotbar slot violates stack canonicality or capacity.</summary>
    InventoryConservation = 4,

    /// <summary>A trade session's reservations or participants disagree with the world state.</summary>
    TradeConservation = 5,

    /// <summary>A party roster is inconsistent with its members or with the registry.</summary>
    PartyConsistency = 6,

    /// <summary>An entity is placed on a map that does not belong to the simulated zone.</summary>
    ZoneMembership = 7,

    /// <summary>An entity is missing a component its archetype requires.</summary>
    RequiredComponent = 8,

    /// <summary>A component names a content definition or map the pinned snapshot does not publish.</summary>
    ContentReference = 9,

    /// <summary>A failure hook injected the violation on purpose.</summary>
    Injected = 10,
}
