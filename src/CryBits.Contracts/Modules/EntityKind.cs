namespace CryBits.Contracts.Modules;

/// <summary>
/// The kind of thing an entity represents.
/// </summary>
/// <remarks>
/// Kinds are wire data and are used to choose a replication and interest policy: never renumber an
/// existing member, only append.
/// </remarks>
public enum EntityKind
{
    /// <summary>A player character.</summary>
    Player = 0,

    /// <summary>A non-player character.</summary>
    Npc = 1,

    /// <summary>An item lying on the ground.</summary>
    GroundItem = 2,

    /// <summary>A purely visual effect entity.</summary>
    Effect = 3,

    /// <summary>A persistent ground area or warning drawn on the map.</summary>
    Area = 4,
}
