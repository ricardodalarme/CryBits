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

/// <summary>
/// The built-in reasons an item or money was made, moved or destroyed.
/// </summary>
/// <remarks>
/// A reason is a short text name, not a number, so a game or module can add its own reason without a
/// database migration. The names here are the ones the built-in features use; any short non-empty name is
/// valid on the ledger.
/// </remarks>
public static class ItemHistoryReasons
{
    /// <summary>A kill's loot or reward.</summary>
    public const string Kill = "kill";

    /// <summary>Loot from the ground.</summary>
    public const string Loot = "loot";

    /// <summary>A shop purchase or sale.</summary>
    public const string Shop = "shop";

    /// <summary>A trade with another character.</summary>
    public const string Trade = "trade";

    /// <summary>A quest hand-in or reward.</summary>
    public const string Quest = "quest";

    /// <summary>An administrative change.</summary>
    public const string Admin = "admin";

    /// <summary>A drop onto the ground.</summary>
    public const string Drop = "drop";

    /// <summary>A pickup from the ground.</summary>
    public const string Pickup = "pickup";

    /// <summary>An item was consumed, or given back when its use was refused.</summary>
    public const string Use = "use";

    /// <summary>An administrator's repair.</summary>
    public const string Repair = "repair";

    /// <summary>Any other change.</summary>
    public const string Other = "other";

    /// <summary>Put into or taken out of a bank.</summary>
    public const string Bank = "bank";

    /// <summary>Materials used and results made by crafting.</summary>
    public const string Crafting = "crafting";

    /// <summary>Items gathered from a spot.</summary>
    public const string Gathering = "gathering";

    /// <summary>Items given or taken by an effect.</summary>
    public const string Effect = "effect";

    /// <summary>Items paid out as a class level reward.</summary>
    public const string LevelReward = "level_reward";

    /// <summary>An item spent as the cost of a spell.</summary>
    public const string Spell = "spell";
}
