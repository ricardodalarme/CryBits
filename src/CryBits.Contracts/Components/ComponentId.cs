namespace CryBits.Contracts.Components;

/// <summary>
/// The stable identity namespace of simulation components.
/// </summary>
/// <remarks>
/// <para>
/// A component identity is a <see cref="ushort"/> that ends up in entity signatures and replicated
/// deltas, so it is a persistence and wire contract. Identities are assigned once and are never
/// reused, renumbered, or reordered; a retired identity leaves a permanent gap.
/// </para>
/// <para>
/// Every identity in this class is registered exactly once in <c>ComponentSchemaCatalog</c>,
/// which pairs it with the component type, its size, and its replication policy.
/// </para>
/// </remarks>
public static class ComponentId
{
    /// <summary>Identifies <c>Position</c>: the authoritative placement of an entity.</summary>
    public const ushort Position = 1;

    /// <summary>Identifies <c>MovementState</c>: the in-flight movement of an entity.</summary>
    public const ushort Movement = 2;

    /// <summary>Identifies <c>VitalPools</c>: health and mana pools.</summary>
    public const ushort Vitals = 3;

    /// <summary>Identifies <c>Appearance</c>: the renderable avatar description.</summary>
    public const ushort Appearance = 4;

    /// <summary>Identifies <c>PlayerProfile</c>: the durable player identity and access level.</summary>
    public const ushort PlayerProfile = 5;

    /// <summary>Identifies <c>NpcState</c>: the server-side non-player character state.</summary>
    public const ushort NpcState = 6;

    /// <summary>Identifies <c>PathFollow</c>: the server-side queued walking path.</summary>
    public const ushort PathFollow = 7;

    /// <summary>Identifies <c>Aggro</c>: the server-side threat target.</summary>
    public const ushort Aggro = 8;

    /// <summary>Identifies <c>AttackState</c>: the server-side attack target and cooldown.</summary>
    public const ushort Combat = 9;

    /// <summary>Identifies <c>ProgressionState</c>: experience, level, and allocated attributes.</summary>
    public const ushort Progression = 10;

    /// <summary>Identifies <c>Spawn</c>: the respawn definition of a spawned non-player character.</summary>
    public const ushort Spawn = 11;

    /// <summary>Identifies <c>ZoneTransfer</c>: a pending transfer between zones.</summary>
    public const ushort ZoneTransfer = 12;

    /// <summary>Identifies <c>InventoryState</c>: the carried item slots.</summary>
    public const ushort Inventory = 13;

    /// <summary>Identifies <c>EquipmentState</c>: the equipped item slots.</summary>
    public const ushort Equipment = 14;

    /// <summary>Identifies <c>HotbarState</c>: the bound quick-access slots.</summary>
    public const ushort Hotbar = 15;

    /// <summary>Identifies <c>ShopSession</c>: the shop an entity currently has open.</summary>
    public const ushort ShopSession = 16;

    /// <summary>Identifies <c>GroundItem</c>: a stack of items lying on the ground.</summary>
    public const ushort GroundItem = 17;

    /// <summary>Identifies <c>DialogueSession</c>: the conversation an entity is in.</summary>
    public const ushort DialogueSession = 18;

    /// <summary>Identifies <c>QuestLog</c>: the quests a character accepted.</summary>
    public const ushort QuestLog = 19;

    /// <summary>Identifies <c>CustomVitals</c>: the game's content-defined vital pools.</summary>
    public const ushort CustomVitals = 20;

    /// <summary>Identifies <c>MapAreaContact</c>: the rectangular map area an entity is inside.</summary>
    public const ushort MapAreaContact = 21;

    /// <summary>Identifies <c>ActiveStatuses</c>: active status effects (buffs/debuffs) on an entity.</summary>
    public const ushort ActiveStatuses = 22;

    /// <summary>Identifies <c>StatusImmunity</c>: server-only diminishing-returns and immunity timers.</summary>
    public const ushort StatusImmunity = 23;

    /// <summary>The level rewards a character is still owed.</summary>
    public const ushort PendingLevelReward = 24;

    /// <summary>The spells a character knows.</summary>
    public const ushort Spellbook = 25;

    /// <summary>The spell being prepared and the projectiles in flight.</summary>
    public const ushort Casting = 26;

    /// <summary>What a player sees of the events on their map.</summary>
    public const ushort EventViews = 27;

    /// <summary>What an NPC remembers between ticks; server only.</summary>
    public const ushort NpcMind = 28;

    /// <summary>The animation a player started by name.</summary>
    public const ushort Emote = 29;

    /// <summary>The NPCs events have hidden from a player; server only.</summary>
    public const ushort HiddenNpcs = 30;

    /// <summary>A player's title and name colour.</summary>
    public const ushort NameStyle = 31;

    /// <summary>The values of the text codes a player was last shown.</summary>
    public const ushort TextValues = 32;
}
