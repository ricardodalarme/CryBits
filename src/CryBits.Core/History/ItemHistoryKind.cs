namespace CryBits.Core.History;

/// <summary>What happened to an item or money in one history entry.</summary>
public enum ItemHistoryKind : byte
{
    /// <summary>The item or money was made (loot, shop stock, quest reward, admin).</summary>
    Created = 0,

    /// <summary>The item or money moved between a character and an NPC, the ground, or another character.</summary>
    Moved = 1,

    /// <summary>The item or money left the character for good (shop purchase currency, consumption, admin).</summary>
    Destroyed = 2,
}

/// <summary>Why an item or money was made, moved or destroyed.</summary>
public enum ItemHistoryReason : byte
{
    /// <summary>A kill's loot or reward.</summary>
    Kill = 0,

    /// <summary>Loot from the ground.</summary>
    Loot = 1,

    /// <summary>A shop purchase or sale.</summary>
    Shop = 2,

    /// <summary>A trade with another character.</summary>
    Trade = 3,

    /// <summary>A quest hand-in or reward.</summary>
    Quest = 4,

    /// <summary>An administrative change.</summary>
    Admin = 5,

    /// <summary>A drop onto the ground.</summary>
    Drop = 6,

    /// <summary>A pickup from the ground.</summary>
    Pickup = 7,

    /// <summary>An item was consumed.</summary>
    Use = 8,

    /// <summary>An administrator's repair.</summary>
    Repair = 9,

    /// <summary>Any other change.</summary>
    Other = 10,

    /// <summary>Put into or taken out of a bank.</summary>
    Bank = 11,

    /// <summary>Materials used and results made by crafting.</summary>
    Crafting = 12,

    /// <summary>Items gathered from a spot.</summary>
    Gathering = 13,
}
