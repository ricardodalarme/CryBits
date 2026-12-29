namespace CryBits.Persistence.Records;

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
