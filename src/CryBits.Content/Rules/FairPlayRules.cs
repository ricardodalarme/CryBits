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

    /// <summary>Seconds after the last hit given or taken during which a player is in combat; zero turns combat off.</summary>
    public int CombatSeconds { get; init; } = 10;

    /// <summary>Seconds monster loot belongs to whoever earned it; zero leaves it free for all.</summary>
    public int LootOwnerSeconds { get; init; } = 30;

    /// <summary>Seconds an item a player drops stays theirs; zero leaves it free for all.</summary>
    public int DropOwnerSeconds { get; init; }

    /// <summary>Seconds an item stays on the ground before it disappears.</summary>
    public int GroundSeconds { get; init; } = 300;

    /// <summary>The most item stacks one zone keeps on the ground; the oldest loot goes first.</summary>
    public int MaxGroundItems { get; init; } = 500;

    /// <summary>Whether every value is inside its range.</summary>
    public bool IsValid =>
        ProtectedBelowLevel >= 0
        && ProtectionSeconds is >= 0 and <= 3600
        && CombatSeconds is >= 0 and <= 3600
        && LootOwnerSeconds is >= 0 and <= 86400
        && DropOwnerSeconds is >= 0 and <= 86400
        && GroundSeconds is >= 10 and <= 86400
        && MaxGroundItems is >= 1 and <= 10000;
}
