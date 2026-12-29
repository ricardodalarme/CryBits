using System.Collections.Immutable;
using System.ComponentModel;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Npcs;

/// <summary>
/// A non-player character archetype with combat stats, behavior, and drops.
/// </summary>
[FormType(
    TextKey = "npc",
    NameHelp = "The NPC name players read when they talk or fight.",
    DescriptionHelp = "A short sentence that explains the NPC.",
    Groups = [
        "General",
        "Appearance",
        "Behavior",
        "Rules",
        "Variation",
        "Stats",
        "Vitals",
        "Rewards",
        "Dialogue",
        "Attack",
    ]
)]
[Definition("npc", List = "npcs", Title = "NPCs")]
public sealed record NpcDefinition : Definition<NpcDefinition>
{
    /// <summary>
    /// Whether players find this NPC marked on the map from anywhere on it: someone who cannot be attacked,
    /// or who trades or talks and does not hunt players.
    /// </summary>
    [Browsable(false)]
    public bool IsLandmark =>
        Unattackable
        || (
            Behavior != NpcBehavior.Aggressive
            && (
                Shop is not null
                || Bank is not null
                || Station is not null
                || Gathering is not null
                || Conversation is not null
                || Dialogue is not null
            )
        );

    /// <summary>The title shown under the name, or <see langword="null"/> for none.</summary>
    [Form("Title", "A second line under the name, such as Blacksmith.", Group = "General")]
    public LocalizationKey? Title { get; init; }

    /// <summary>The colour the sprite is multiplied with.</summary>
    [Form("Colour", "Colours the sprite, written as #RRGGBB. Empty keeps the picture as it is.", Group = "Appearance")]
    public LookTint Tint { get; init; } = LookTint.White;

    /// <summary>Whether no attack or spell can harm the NPC.</summary>
    [Form("Cannot be attacked", "No attack or spell can harm this NPC.", Group = "Behavior")]
    public bool Unattackable { get; init; }

    /// <summary>
    /// Whether it is a boss: players see its health bar and phase across the top of the screen, and everyone
    /// who helped to kill it finds loot of their own.
    /// </summary>
    [Form(
        "Boss",
        "Players see a large health bar with the phase, one phase for each 'health below' rule, and everyone who helped kill it gets loot of their own.",
        Group = "Behavior"
    )]
    public bool Boss { get; init; }

    /// <summary>
    /// Whether a boss leaves loot on every kill. Off, each player gets its loot once per real day, so a
    /// fresh copy of the dungeon cannot be farmed.
    /// </summary>
    [Form(
        "Boss pays on every kill",
        "Off, each player gets a boss's loot once per real day. Only for bosses.",
        Group = "Behavior"
    )]
    public bool LootEveryKill { get; init; }

    /// <summary>The side the NPC belongs to, such as <c>town</c>; empty for none.</summary>
    [Form("Faction", "The side the NPC is on, such as town or beasts.", Group = "Behavior", Trim = true)]
    public string Faction { get; init; } = string.Empty;

    /// <summary>The factions whose NPCs it attacks on sight.</summary>
    [Form(
        "Attacks factions",
        "NPCs of these factions are attacked on sight. Separate with commas.",
        Group = "Behavior"
    )]
    public ImmutableArray<string> Enemies
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>How the NPC attacks, or <see langword="null"/> to hit the tile in front.</summary>
    [Form(
        "Has its own attack",
        "Turn on for a weapon that reaches or swings differently from the game's combat rules.",
        Group = "Attack"
    )]
    public WeaponProfile? Weapon { get; init; }

    /// <summary>A stronger kind that sometimes appears in this one's place.</summary>
    [Form("Rare version", "A stronger NPC that sometimes appears in this one's place.", Group = "Variation")]
    public ContentId<NpcDefinition>? RareVersion { get; init; }

    /// <summary>The chance per thousand appearances of the rare version.</summary>
    [Form(
        "Rare chance ‰",
        "Out of a thousand appearances, how many are the rare version.",
        Group = "Variation",
        Min = 0,
        Max = 1000
    )]
    public int RareChancePerMille { get; init; }

    /// <summary>The behaviour rules, read in order; empty uses the basic <see cref="Behavior"/>.</summary>
    [Form("Rules", "Read from the top; the first that fits wins. Empty uses the behavior above.", Group = "Rules")]
    public ImmutableArray<BehaviorRule> Rules
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>How far from where it appeared the NPC gives up a fight; zero never does.</summary>
    [Form(
        "Gives up after (tiles)",
        "Led this far from where it appeared, it walks back and heals. Zero never does.",
        Group = "Behavior",
        Min = 0
    )]
    public int LeashTiles { get; init; }

    /// <summary>The asset used to render the NPC.</summary>
    [Form("Sprite", "The sprite drawn for the NPC.", Group = "Appearance")]
    public required AssetId Sprite { get; init; }

    /// <summary>The decision policy the NPC follows.</summary>
    [Form("Behavior", "The decision policy the NPC follows.", Group = "Behavior")]
    public required NpcBehavior Behavior { get; init; }

    /// <summary>The NPC attributes used by combat resolution.</summary>
    [Form(Group = "Stats")]
    public required StatBlock Stats { get; init; }

    /// <summary>The NPC vital pool.</summary>
    [Form(Group = "Vitals")]
    public required Vitals Vitals { get; init; }

    /// <summary>The distance in tiles at which the NPC notices a character.</summary>
    [Form("Aggro range (tiles)", "The distance at which the NPC notices a character.", Group = "Behavior", Min = 0)]
    public required int AggroRangeTiles { get; init; }

    /// <summary>The movement speed in world units per tick.</summary>
    [Form("Movement speed", "The movement speed in world units per tick.", Group = "Behavior", Min = 1)]
    public required int MovementSpeed { get; init; }

    /// <summary>The experience granted to a character that defeats the NPC. Zero grants none.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    [Form("Experience reward", "The experience granted when the NPC is defeated.", Group = "Rewards", Min = 0)]
    public long ExperienceReward
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    }

    /// <summary>The independently rolled loot table of the NPC.</summary>
    [Form("Loot", "The independently rolled loot table of the NPC.", Group = "Rewards")]
    public ImmutableArray<LootEntry> Drops
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>Shared loot tables rolled when the NPC dies, after <see cref="Drops"/>.</summary>
    [Form("Loot tables", "Shared loot tables rolled when this NPC dies.", Group = "Rewards")]
    public ImmutableArray<ContentId<LootTableDefinition>> LootTables
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>How the NPC reacts to each damage type; a missing type is neutral.</summary>
    [Form(Hidden = true)]
    public ImmutableArray<DamageResistance> Resistances
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>
    /// The localization key of the dialogue shown when a character talks to the NPC, or
    /// <see langword="null"/> when the NPC has no dialogue.
    /// </summary>
    [Form("What the NPC says", "The plain line the NPC says when it has no conversation.", Group = "Dialogue")]
    public LocalizationKey? Dialogue { get; init; }

    /// <summary>
    /// The conversation held when a character talks to the NPC. It replaces <see cref="Dialogue"/>.
    /// </summary>
    [Form(
        "Conversation",
        "The dialogue tree the NPC holds when talked to; it replaces the plain line.",
        Group = "Dialogue"
    )]
    public ContentId<DialogueDefinition>? Conversation { get; init; }

    /// <summary>
    /// The shop the NPC opens when talked to, or <see langword="null"/> when it has no shop.
    /// </summary>
    /// <exception cref="ArgumentException">The value is an empty <see cref="ContentId{T}"/>.</exception>
    [Form("Shop", "The shop the NPC opens when talked to.", Group = "Rewards")]
    public ContentId<ShopDefinition>? Shop
    {
        get;
        init
        {
            if (value is { IsEmpty: true })
            {
                throw new ArgumentException(
                    "An optional shop reference must be null or a non-empty content identity.",
                    nameof(Shop)
                );
            }

            field = value;
        }
    }

    /// <summary>The bank the NPC opens when talked to, or <see langword="null"/> when it keeps none.</summary>
    [Form("Bank", "The bank the NPC opens when talked to.", Group = "Rewards")]
    public ContentId<BankDefinition>? Bank { get; init; }

    /// <summary>The crafting place the NPC offers when talked to, or <see langword="null"/> when it offers none.</summary>
    [Form("Crafting place", "Talking to it opens crafting here, as for an anvil or a smith.", Group = "Rewards")]
    public ContentId<CraftingStationDefinition>? Station { get; init; }

    /// <summary>The gathering spot the NPC is, or <see langword="null"/> when nothing is gathered from it.</summary>
    [Form("Gathering spot", "Interacting with it gathers from it, as from a tree or a vein.", Group = "Rewards")]
    public ContentId<GatheringDefinition>? Gathering { get; init; }

    /// <summary>The combat level of the NPC, used for level-difference experience scaling. Defaults to 1.</summary>
    [Form("Level", "Used when experience scales with the level difference to the player.", Group = "Rewards", Min = 1)]
    public int Level { get; init; } = 1;

    /// <summary>The delay in seconds before a defeated NPC respawns.</summary>
    [Form("Respawn seconds", "The delay before a defeated NPC appears again.", Group = "Behavior", Min = 0)]
    public required int RespawnSeconds { get; init; }

    /// <summary>When the NPC is in the world. It needs a clock in the rules.</summary>
    [Form(
        "Appears",
        "When this NPC is in the world. Day and night come from the clock in the rules.",
        Group = "Behavior"
    )]
    public NpcPresence Appears { get; init; }

    /// <summary>The spells this monster casts, tried in order.</summary>
    [Form("Spells", "Spells the NPC casts in a fight, tried in this order.", Group = "Behavior")]
    public ImmutableArray<ContentId<SpellDefinition>> Spells
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];
}
