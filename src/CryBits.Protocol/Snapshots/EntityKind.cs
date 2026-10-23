namespace CryBits.Protocol.Snapshots;

/// <summary>
/// The kind of thing a spawned entity represents.
/// </summary>
/// <remarks>
/// <para>
/// This is the protocol-local mirror of the simulation replication kind. The
/// protocol package must not reference <c>CryBits.Simulation.Contracts</c>
/// (layer inversion), so the numeric wire values are declared here as well.
/// </para>
/// <para>
/// Kinds are wire data: never renumber an existing member, only append. The
/// server maps its simulation kind onto this value before encoding.
/// </para>
/// </remarks>
public enum EntityKind : byte
{
    /// <summary>A player character.</summary>
    Player = 0,

    /// <summary>A non-player character.</summary>
    Npc = 1,

    /// <summary>An item lying on the ground.</summary>
    GroundItem = 2,

    /// <summary>A purely visual effect entity.</summary>
    Effect = 3,
}
