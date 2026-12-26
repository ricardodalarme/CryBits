using CryBits.Content.Localization;
using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.ComponentModel;

namespace CryBits.Content.Definitions;

/// <summary>
/// A non-player character archetype with combat stats, behavior, and drops.
/// </summary>
public sealed record NpcDefinition : Definition<NpcDefinition>
{
    private readonly ContentId<ShopDefinition>? _shop;
    private readonly long _experienceReward;
    private readonly ImmutableArray<LootEntry> _drops = [];
    private readonly ImmutableArray<DamageResistance> _resistances = [];
    private readonly ImmutableArray<ContentId<LootTableDefinition>> _lootTables = [];

    private readonly ImmutableArray<BehaviorRule> _rules = [];

    /// <summary>
    /// Whether players find this NPC marked on the map from anywhere on it: someone who cannot be attacked,
    /// or who trades or talks and does not hunt players.
    /// </summary>
    [Browsable(false)]
    public bool IsLandmark =>
        Unattackable
        || (Behavior != NpcBehavior.Aggressive && (Shop is not null || Conversation is not null || Dialogue is not null));

    /// <summary>The title shown under the name, or <see langword="null"/> for none.</summary>
    public LocalizationKey? Title { get; init; }

    /// <summary>The colour the sprite is multiplied with.</summary>
    public LookTint Tint { get; init; } = LookTint.White;

    /// <summary>Whether no attack or spell can harm the NPC.</summary>
    [DisplayName("Cannot be attacked")]
    public bool Unattackable { get; init; }

    /// <summary>
    /// Whether it is a boss: players see its health bar and phase across the top of the screen, and everyone
    /// who helped to kill it finds loot of their own.
    /// </summary>
    [DisplayName("Boss")]
    public bool Boss { get; init; }

    /// <summary>
    /// Whether a boss leaves loot on every kill. Off, each player gets its loot once per real day, so a
    /// fresh copy of the dungeon cannot be farmed.
    /// </summary>
    [DisplayName("Boss pays on every kill")]
    public bool LootEveryKill { get; init; }

    /// <summary>The side the NPC belongs to, such as <c>town</c>; empty for none.</summary>
    public string Faction { get; init; } = string.Empty;

    /// <summary>The factions whose NPCs it attacks on sight.</summary>
    public ImmutableArray<string> Enemies { get; init => field = ContentArrays.Normalize(value); } = [];

    /// <summary>How the NPC attacks, or <see langword="null"/> to hit the tile in front.</summary>
    public WeaponProfile? Weapon { get; init; }

    /// <summary>A stronger kind that sometimes appears in this one's place.</summary>
    [DisplayName("Rare version")]
    public ContentId<NpcDefinition>? RareVersion { get; init; }

    /// <summary>The chance per thousand appearances of the rare version.</summary>
    [DisplayName("Rare chance ‰")]
    public int RareChancePerMille { get; init; }

    /// <summary>The behaviour rules, read in order; empty uses the basic <see cref="Behavior"/>.</summary>
    public ImmutableArray<BehaviorRule> Rules
    {
        get => _rules;
        init => _rules = ContentArrays.Normalize(value);
    }

    /// <summary>How far from where it appeared the NPC gives up a fight; zero never does.</summary>
    [DisplayName("Gives up after (tiles)")]
    public int LeashTiles { get; init; }

    /// <summary>The asset used to render the NPC.</summary>
    public required AssetId Sprite { get; init; }

    /// <summary>The decision policy the NPC follows.</summary>
    public required NpcBehavior Behavior { get; init; }

    /// <summary>The NPC attributes used by combat resolution.</summary>
    public required StatBlock Stats { get; init; }

    /// <summary>The NPC vital pool.</summary>
    public required Vitals Vitals { get; init; }

    /// <summary>The distance in tiles at which the NPC notices a character.</summary>
    public required int AggroRangeTiles { get; init; }

    /// <summary>The movement speed in world units per tick.</summary>
    public required int MovementSpeed { get; init; }

    /// <summary>The experience granted to a character that defeats the NPC. Zero grants none.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long ExperienceReward
    {
        get => _experienceReward;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _experienceReward = value;
        }
    }

    /// <summary>The independently rolled loot table of the NPC.</summary>
    public ImmutableArray<LootEntry> Drops
    {
        get => _drops;
        init => _drops = ContentArrays.Normalize(value);
    }

    /// <summary>Shared loot tables rolled when the NPC dies, after <see cref="Drops"/>.</summary>
    [DisplayName("Loot tables")]
    [Description("Shared loot tables rolled when this NPC dies.")]
    public ImmutableArray<ContentId<LootTableDefinition>> LootTables
    {
        get => _lootTables;
        init => _lootTables = ContentArrays.Normalize(value);
    }

    /// <summary>How the NPC reacts to each damage type; a missing type is neutral.</summary>
    public ImmutableArray<DamageResistance> Resistances
    {
        get => _resistances;
        init => _resistances = ContentArrays.Normalize(value);
    }

    /// <summary>
    /// The localization key of the dialogue shown when a character talks to the NPC, or
    /// <see langword="null"/> when the NPC has no dialogue.
    /// </summary>
    public LocalizationKey? Dialogue { get; init; }

    /// <summary>
    /// The conversation held when a character talks to the NPC. It replaces <see cref="Dialogue"/>.
    /// </summary>
    public ContentId<DialogueDefinition>? Conversation { get; init; }

    /// <summary>
    /// The shop the NPC opens when talked to, or <see langword="null"/> when it has no shop.
    /// </summary>
    /// <exception cref="ArgumentException">The value is an empty <see cref="ContentId{T}"/>.</exception>
    public ContentId<ShopDefinition>? Shop
    {
        get => _shop;
        init
        {
            if (value is { IsEmpty: true })
            {
                throw new ArgumentException(
                    "An optional shop reference must be null or a non-empty content identity.",
                    nameof(Shop));
            }

            _shop = value;
        }
    }

    /// <summary>The combat level of the NPC, used for level-difference experience scaling. Defaults to 1.</summary>
    [DisplayName("Level")]
    [Description("The combat level of the NPC, used when experience scales by level difference.")]
    public int Level { get; init; } = 1;

    /// <summary>The delay in seconds before a defeated NPC respawns.</summary>
    public required int RespawnSeconds { get; init; }

    /// <summary>When the NPC is in the world. It needs a clock in the rules.</summary>
    [DisplayName("Appears")]
    [Description("When this NPC is in the world. Day and night come from the clock in the rules.")]
    public NpcPresence Appears { get; init; }

    /// <summary>The spells this monster casts, tried in order.</summary>
    public ImmutableArray<ContentId<SpellDefinition>> Spells { get; init => field = ContentArrays.Normalize(value); } = [];
}
