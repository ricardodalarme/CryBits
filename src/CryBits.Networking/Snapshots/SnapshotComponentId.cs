using CryBits.Core.Ids;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Stable component identities carried by snapshot records.
/// </summary>
/// <remarks>
/// <para>
/// These are the protocol-local mirror of the simulation component ids. The
/// protocol package never references <c>CryBits.Contracts</c>, so the
/// numeric values are declared here as well; they are wire data and must never be
/// renumbered or reused.
/// </para>
/// <para>
/// An update carries a 64-bit mask whose bit <c>1 &lt;&lt; (id - 1)</c> marks a
/// changed component. Ids above 64 are forward-compatible: they travel in the
/// component set but cannot be masked. A decoder compares only
/// <see cref="KnownMask"/> bits against the components it could parse, so an
/// unknown-but-maskable id in 1..64 (a component a newer server declares) stays
/// in the mask and is preserved for the caller while the known components still
/// have to match exactly. An encoder is stricter: it must not emit a mask bit for
/// an id this build does not declare, because the mask is derived from the
/// component set it scans.
/// </para>
/// <para>
/// This type only declares identities. The inventory changed-field mask and every
/// component-body payload format are owned by W7-F and W4-H; the protocol codec
/// never interprets a body.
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

    /// <summary>
    /// Path following state. Server-only: the default spawn policy never requires
    /// it and the server normally filters it from observer snapshots, but the id
    /// stays encodable so a server that replicates it can.
    /// </summary>
    public const ushort PathFollow = 7;

    /// <summary>
    /// Threat state. Server-only: the default spawn policy never requires it and
    /// the server normally filters it from observer snapshots, but the id stays
    /// encodable so a server that replicates it can.
    /// </summary>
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

    /// <summary>Items lying on the ground, visible to clients in the zone.</summary>
    public const ushort GroundItem = 17;

    /// <summary>
    /// The open conversation an entity is in. Server-only: the default filter never
    /// replicates it, but the id stays encodable so a server that replicates it can.
    /// </summary>
    public const ushort DialogueSession = 18;

    /// <summary>The quests a character accepted and handed in.</summary>
    public const ushort QuestLog = 19;

    /// <summary>The owner's content-defined vital pools.</summary>
    public const ushort CustomVitals = 20;

    /// <summary>The rectangular map area an entity is inside. Server-only.</summary>
    public const ushort MapAreaContact = 21;

    /// <summary>Active status effects on an entity. Public for players and NPCs.</summary>
    public const ushort ActiveStatuses = 22;

    /// <summary>Diminishing-returns and immunity timers. Server-only.</summary>
    public const ushort StatusImmunity = 23;

    /// <summary>Level rewards still owed. Server-only; the number matches the simulation's.</summary>
    public const ushort PendingLevelReward = 24;

    /// <summary>Known spells and their cooldowns. Sent to the owner only.</summary>
    public const ushort Spellbook = 25;

    /// <summary>The spell being prepared and the projectiles in flight. Public.</summary>
    public const ushort Casting = 26;

    /// <summary>What a player sees of the events on their map.</summary>
    public const ushort EventViews = 27;

    /// <summary>The animation a player started by name. Public; 28 is server-only.</summary>
    public const ushort Emote = 29;

    /// <summary>A player's title and name colour. Public; 30 is server-only.</summary>
    public const ushort NameStyle = 31;

    /// <summary>The values of the text codes the player was last shown.</summary>
    public const ushort TextValues = 32;

    /// <summary>The highest id this build declares.</summary>
    public const ushort Highest = TextValues;

    /// <summary>Returns whether this build declares <paramref name="id"/>.</summary>
    /// <param name="id">Component id to test.</param>
    /// <returns><see langword="true"/> for an id in 1..<see cref="Highest"/>.</returns>
    public static bool IsKnown(ushort id)
    {
        return id is >= Position and <= Highest;
    }

    /// <summary>
    /// Mask bits this build declares: the union of <see cref="Mask(ushort)"/> for
    /// every id in 1..<see cref="Highest"/>.
    /// </summary>
    /// <remarks>
    /// A decoder validates an update mask only on these bits, so a newer server can
    /// set the bit of a component id this build does not declare yet without
    /// failing the whole snapshot. Ids above 64 contribute nothing because they
    /// cannot be represented in the 64-bit mask.
    /// </remarks>
    public static ulong KnownMask { get; } = ComputeKnownMask();

    /// <summary>Returns the update-mask bit of a component.</summary>
    /// <param name="id">Component id.</param>
    /// <returns>The bit for ids 1..64, or zero for an id that cannot be masked.</returns>
    public static ulong Mask(ushort id)
    {
        return id is >= 1 and <= 64 ? 1UL << (id - 1) : 0;
    }

    private static ulong ComputeKnownMask()
    {
        ulong mask = 0;
        for (ushort id = Position; id <= Highest; id++)
        {
            mask |= Mask(id);
        }

        return mask;
    }
}
