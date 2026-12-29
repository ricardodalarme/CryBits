using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Quests;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Maps;

/// <summary>The things a game maker can place on a map without writing commands.</summary>
public enum ReadyObjectKind
{
    /// <summary>Gives each player its item once; optionally locked with a key item.</summary>
    Chest = 0,

    /// <summary>Says a line when read.</summary>
    Sign = 1,

    /// <summary>Hurts whoever steps on it.</summary>
    Spikes = 2,

    /// <summary>Blocks the way until the player brings the key item; opens for that player only.</summary>
    LockedDoor = 3,

    /// <summary>Turns a switch on for the whole world.</summary>
    Lever = 4,

    /// <summary>Blocks the way for everyone until its switch is on.</summary>
    Gate = 5,

    /// <summary>Unseen: gives each player its item the first time they arrive at the map.</summary>
    Welcome = 6,

    /// <summary>Gives each player its item once per game day; optionally locked with a key item.</summary>
    DailyChest = 7,

    /// <summary>Gives its item once to the first player in the world who opens it; optionally locked with a key.</summary>
    SharedChest = 8,

    /// <summary>Moves whoever steps on it to a chosen map and tile.</summary>
    Teleporter = 9,

    /// <summary>A bed or campfire that restores health and mana when used.</summary>
    Rest = 10,

    /// <summary>Binds where the player returns after dying.</summary>
    RespawnShrine = 11,

    /// <summary>An item on the ground that disappears when picked up and reappears after a delay.</summary>
    Pickup = 12,

    /// <summary>Holds its switch on for the whole world while someone stands on it.</summary>
    PressurePlate = 13,

    /// <summary>Gives each player its item again a while after they gathered it.</summary>
    GatheringSpot = 14,

    /// <summary>Offers up to three quests to choose from.</summary>
    QuestBoard = 15,

    /// <summary>Another copy of an event the game already has; changing the event changes every copy.</summary>
    MyObject = 16,

    /// <summary>Blocks the way until every monster on the map is defeated.</summary>
    MonsterGate = 17,

    /// <summary>Climbs to a chosen map and tile when the player interacts with it.</summary>
    Ladder = 18,

    /// <summary>Covers a secret walkable tile until a player steps into it.</summary>
    HiddenPassage = 19,
}

/// <summary>What the form of a ready object was filled in with. A kind reads only the fields it needs.</summary>
public sealed record ReadyObject(ReadyObjectKind Kind)
{
    /// <summary>The chest's content, the pickup's item, or the door's key.</summary>
    public ContentId<ItemDefinition> Item { get; init; }

    /// <summary>An optional key item required to open a chest.</summary>
    public ContentId<ItemDefinition> Key { get; init; }

    /// <summary>How many items are given, or how much damage spikes do.</summary>
    public int Amount { get; init; } = 1;

    /// <summary>The quests a board offers; the first is needed.</summary>
    public ContentId<QuestDefinition> Quest { get; init; }

    /// <summary>The second quest of a board.</summary>
    public ContentId<QuestDefinition> SecondQuest { get; init; }

    /// <summary>The third quest of a board.</summary>
    public ContentId<QuestDefinition> ThirdQuest { get; init; }

    /// <summary>The event another copy is placed of.</summary>
    public ContentId<EventDefinition> Event { get; init; }

    /// <summary>How many seconds pass before a pickup reappears or a spot can be gathered again.</summary>
    public int Seconds { get; init; } = 30;

    /// <summary>The destination map of a teleporter or ladder.</summary>
    public MapId TargetMap { get; init; }

    /// <summary>The destination tile of a teleporter or ladder.</summary>
    public TilePosition TargetPosition { get; init; }

    /// <summary>The line said: by a sign, a locked door, a closed gate, a shrine, a bed, or a chest.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>The name a lever and its gate share.</summary>
    public string Switch { get; init; } = string.Empty;

    /// <summary>How it looks before it is used.</summary>
    public AssetId Picture { get; init; }

    /// <summary>How it looks after it is used.</summary>
    public AssetId PictureAfter { get; init; }
}
