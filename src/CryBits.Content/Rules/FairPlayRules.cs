namespace CryBits.Content.Rules;

/// <summary>
/// The rules that protect players: whether they can hurt each other, what a fight holds back, and who may
/// take what lies on the ground.
/// </summary>
public sealed record FairPlayRules
{
    /// <summary>The rules of a game that does not choose any: no player combat and owned loot.</summary>
    public static FairPlayRules Default { get; } = new();

    /// <summary>Whether players can hurt each other on maps that follow the game's rule.</summary>
    public bool PlayersCanFight { get; init; }

    /// <summary>Whether members of one party can hurt each other.</summary>
    public bool PartyCanHurt { get; init; }

    /// <summary>Players below this level cannot attack or be attacked by players; zero protects nobody.</summary>
    public int ProtectedBelowLevel { get; init; }

    /// <summary>Seconds a player cannot be hit by players after respawning or changing maps.</summary>
    public int ProtectionSeconds { get; init; } = 5;

    /// <summary>Seconds a hit given to or taken from a monster keeps a player in combat; zero turns it off.</summary>
    public int CombatSeconds { get; init; } = 10;

    /// <summary>Seconds monster loot belongs to whoever earned it; zero leaves it free for all.</summary>
    public int LootOwnerSeconds { get; init; } = 30;

    /// <summary>Seconds an item a player drops stays theirs; zero leaves it free for all.</summary>
    public int DropOwnerSeconds { get; init; }

    /// <summary>Seconds an item stays on the ground before it disappears.</summary>
    public int GroundSeconds { get; init; } = 300;

    /// <summary>The most item stacks one zone keeps on the ground; the oldest loot goes first.</summary>
    public int MaxGroundItems { get; init; } = 500;

    /// <summary>Seconds a hit between players keeps both sides in combat; zero turns it off.</summary>
    public int PlayerCombatSeconds { get; init; } = 10;

    /// <summary>Whether leaving or losing the connection in combat keeps the character in the world until the fight ends.</summary>
    public bool LingerInCombat { get; init; } = true;

    /// <summary>Whether players can trade while in combat.</summary>
    public bool TradeInCombat { get; init; }

    /// <summary>How many tiles apart players can be to start a trade; zero allows any distance on the map.</summary>
    public int TradeReachTiles { get; init; } = 5;

    /// <summary>Whether players can change equipment while in combat.</summary>
    public bool EquipInCombat { get; init; }

    /// <summary>Whether players can use consumables while in combat.</summary>
    public bool UseItemsInCombat { get; init; } = true;

    /// <summary>Whether players can use an item that teleports while in combat.</summary>
    public bool TeleportInCombat { get; init; }

    /// <summary>Whether pools keep regenerating while in combat.</summary>
    public bool RegenInCombat { get; init; } = true;

    /// <summary>The largest level gap at which players can fight; zero allows any gap.</summary>
    public int MaxLevelDifference { get; init; } = 0;

    /// <summary>Damage between players, as a percentage of the normal damage.</summary>
    public int PlayerDamagePercent { get; init; } = 100;

    /// <summary>Whether a player talking to an NPC or shopping cannot be hit by players.</summary>
    public bool ProtectWhileBusy { get; init; } = true;

    /// <summary>Whether every value is inside its range.</summary>
    public bool IsValid =>
        ProtectedBelowLevel >= 0
        && ProtectionSeconds is >= 0 and <= 3600
        && CombatSeconds is >= 0 and <= 3600
        && LootOwnerSeconds is >= 0 and <= 86400
        && DropOwnerSeconds is >= 0 and <= 86400
        && GroundSeconds is >= 10 and <= 86400
        && MaxGroundItems is >= 1 and <= 10000
        && PlayerCombatSeconds is >= 0 and <= 3600
        && MaxLevelDifference >= 0
        && TradeReachTiles is >= 0 and <= 100
        && PlayerDamagePercent is >= 0 and <= 1000;
}
