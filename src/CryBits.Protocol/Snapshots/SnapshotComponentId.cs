using CryBits.Core.Ids;

namespace CryBits.Protocol.Snapshots;

/// <summary>
/// Stable component identities carried by snapshot records.
/// </summary>
/// <remarks>
/// <para>
/// These are the protocol-local mirror of the simulation component ids. The
/// protocol package never references <c>CryBits.Simulation.Contracts</c>, so the
/// numeric values are declared here as well; they are wire data and must never be
/// renumbered or reused.
/// </para>
/// <para>
/// An update carries a 64-bit mask whose bit <c>1 &lt;&lt; (id - 1)</c> marks a
/// changed component. Ids above 64 are forward-compatible: they travel in the
/// component set but cannot be masked.
/// </para>
/// </remarks>
public static class SnapshotComponentId
{
    /// <summary>Placement of an entity.</summary>
    public const ushort Position = 1;

    /// <summary>Movement state of an entity.</summary>
    public const ushort Movement = 2;

    /// <summary>Health and mana pools of an entity.</summary>
    public const ushort Vitals = 3;

    /// <summary>Visual appearance of an entity.</summary>
    public const ushort Appearance = 4;

    /// <summary>Persistent player identity.</summary>
    public const ushort PlayerProfile = 5;

    /// <summary>Non-player character state.</summary>
    public const ushort NpcState = 6;

    /// <summary>Path following state; server-only and never replicated.</summary>
    public const ushort PathFollow = 7;

    /// <summary>Threat state; server-only and never replicated.</summary>
    public const ushort Aggro = 8;

    /// <summary>Combat state of an entity.</summary>
    public const ushort Combat = 9;

    /// <summary>Experience and attributes of an entity.</summary>
    public const ushort Progression = 10;

    /// <summary>Spawn bookkeeping for a non-player character.</summary>
    public const ushort Spawn = 11;

    /// <summary>Pending zone transfer of a player.</summary>
    public const ushort ZoneTransfer = 12;

    /// <summary>Inventory slots; large component with a changed-field mask.</summary>
    public const ushort Inventory = 13;

    /// <summary>Equipped items.</summary>
    public const ushort Equipment = 14;

    /// <summary>Hotbar assignment.</summary>
    public const ushort Hotbar = 15;

    /// <summary>Open shop session.</summary>
    public const ushort ShopSession = 16;

    /// <summary>The highest id this build declares.</summary>
    public const ushort Highest = ShopSession;

    /// <summary>Returns whether this build declares <paramref name="id"/>.</summary>
    /// <param name="id">Component id to test.</param>
    /// <returns><see langword="true"/> for an id in 1..<see cref="Highest"/>.</returns>
    public static bool IsKnown(ushort id)
    {
        return id is >= Position and <= Highest;
    }

    /// <summary>Returns the update-mask bit of a component.</summary>
    /// <param name="id">Component id.</param>
    /// <returns>The bit for ids 1..64, or zero for an id that cannot be masked.</returns>
    public static ulong Mask(ushort id)
    {
        return id is >= 1 and <= 64 ? 1UL << (id - 1) : 0;
    }
}
