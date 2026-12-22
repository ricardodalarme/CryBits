namespace CryBits.Presentation.Views;

/// <summary>
/// What a replicated entity represents, as the presentation layer sees it.
/// </summary>
/// <remarks>
/// <para>
/// This is a presentation-local mirror of the protocol and simulation replication kinds. The
/// presentation package references neither, so the numeric values are declared here as well; they
/// mirror the wire values and must be appended to, never renumbered.
/// </para>
/// <para>
/// The kind is view metadata: it selects the renderer and the UI affordances, and it never
/// participates in authoritative simulation.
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
