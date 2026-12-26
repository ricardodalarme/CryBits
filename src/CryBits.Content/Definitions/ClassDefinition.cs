using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>
/// A playable archetype with base attributes, starting equipment, and a spawn point.
/// </summary>
[FormType(TextKey = "class",
    NameHelp = "The class name players read when choosing a class.",
    DescriptionHelp = "A short sentence that explains the class.",
    Groups = ["General", "Appearance", "Base stats", "Base vitals", "Spawn", "Growth", "Class change"])]
[Definition("class", List = "classes", Title = "Classes")]
public sealed record ClassDefinition : Definition<ClassDefinition>
{
    private readonly AssetId? _femaleSprite;
    private readonly ContentId<ClassDefinition>? _parentClass;
    private readonly ImmutableArray<ItemStackDefinition> _startingItems = [];
    private readonly ImmutableArray<LookDefinition> _looks = [];
    private readonly ImmutableArray<DamageResistance> _resistances = [];
    private readonly ImmutableArray<AttributeModifier> _modifiers = [];
    private readonly ImmutableArray<StatModifier> _statModifiers = [];
    private readonly ImmutableArray<long> _experienceTable = [];
    private readonly ImmutableArray<LevelRewardDefinition> _levelRewards = [];

    /// <summary>The asset used to render the male avatar, and the default avatar for both genders.</summary>
    [Form("Sprite", "The sheet drawn for the default avatar.", Group = "Appearance")]
    public required AssetId Sprite { get; init; }

    /// <summary>
    /// Whether this class is locked at character creation and can only be reached by class promotion or effect.
    /// </summary>
    [Form("Locked", "A locked class cannot be chosen for a new character; it is reached by changing class.", Group = "Class change")]
    public bool Locked { get; init; }

    /// <summary>
    /// Optional parent class in a class tree (e.g. Knight promotes to Paladin).
    /// When set, only characters of this parent class may promote into this class.
    /// </summary>
    /// <exception cref="ArgumentException">The value is an empty <see cref="ContentId{T}"/>.</exception>
    [Form("Promoted from", "Only characters of this class may change into it; empty allows every class.", Group = "Class change")]
    public ContentId<ClassDefinition>? ParentClass
    {
        get => _parentClass;
        init
        {
            if (value is { IsEmpty: true })
            {
                throw new ArgumentException(
                    "An optional parent class reference must be null or a non-empty content identity.",
                    nameof(ParentClass));
            }

            _parentClass = value;
        }
    }

    /// <summary>Minimum level required to promote into this class. Zero means no level requirement.</summary>
    [Form("Required level", "The lowest level that may change into this class. 0 means any level.", Group = "Class change", Min = 0)]
    public int RequiredLevel { get; init; }

    /// <summary>Whether changing into this class keeps the character's current level. Defaults to <see langword="true"/>.</summary>
    [Form("Keep level", "Whether changing into this class keeps the level. Otherwise the character starts again at level 1.", Group = "Class change")]
    public bool KeepLevelOnChange { get; init; } = true;

    /// <summary>Whether changing into this class refunds allocated stat points back to unspent points.</summary>
    [Form("Return stat points", "Whether changing into this class returns the spent stat points.", Group = "Class change")]
    public bool ResetStatsOnChange { get; init; }

    /// <summary>Optional per-class override for stat points granted per level; <see langword="null"/> uses global rules.</summary>
    [Form("Stat points per level", "Points to spend for each level. -1 uses the number in the game rules.", Group = "Growth", Min = -1)]
    public int? StatPointsPerLevel { get; init; }

    /// <summary>Optional per-class experience formula (variables: <c>level</c>, <c>base</c>); empty uses global curve.</summary>
    [Form("Experience formula", "Total experience needed for a level, from 'level' and 'base'. Empty uses the game rules.", Group = "Growth")]
    public string? ExperienceFormula { get; init; }

    /// <summary>
    /// Optional per-class explicit experience table (index 0 = level 2, index k = level k + 2).
    /// Overrides <see cref="ExperienceFormula"/> and global rules when non-empty.
    /// </summary>
    [Form(Group = "Growth")]
    public ImmutableArray<long> ExperienceTable
    {
        get => _experienceTable;
        init => _experienceTable = ContentArrays.Normalize(value);
    }

    /// <summary>Rewards granted automatically when a character of this class reaches chosen levels.</summary>
    [Form(Group = "Growth")]
    public ImmutableArray<LevelRewardDefinition> LevelRewards
    {
        get => _levelRewards;
        init => _levelRewards = ContentArrays.Normalize(value);
    }

    /// <summary>
    /// The asset used to render the female avatar, or <see langword="null"/> to reuse
    /// <see cref="Sprite"/> for female characters.
    /// </summary>
    /// <exception cref="ArgumentException">The value is an empty <see cref="AssetId"/>.</exception>
    [Form("Female sprite", "The sheet drawn for a female avatar; empty reuses the sprite.", Group = "Appearance")]
    public AssetId? FemaleSprite
    {
        get => _femaleSprite;
        init
        {
            if (value is { IsEmpty: true })
            {
                throw new ArgumentException(
                    "An optional female sprite reference must be null or a non-empty asset identity.",
                    nameof(FemaleSprite));
            }

            _femaleSprite = value;
        }
    }

    /// <summary>The genders that may select this class.</summary>
    public required Gender AllowedGenders { get; init; }

    /// <summary>The attributes the class starts with.</summary>
    [Form(Group = "Base stats")]
    public required StatBlock BaseStats { get; init; }

    /// <summary>The vital pool the class starts with.</summary>
    [Form(Group = "Base vitals")]
    public required Vitals BaseVitals { get; init; }

    /// <summary>How the class reacts to each damage type; a missing type is neutral.</summary>
    [Form(Hidden = true)]
    public ImmutableArray<DamageResistance> Resistances
    {
        get => _resistances;
        init => _resistances = ContentArrays.Normalize(value);
    }

    /// <summary>The class's own flat and percent changes to the primary attributes.</summary>
    [Form("Attribute growth", "Attribute changes of the class. Tick 'Per level' to add the amount for every level.", Group = "Growth")]
    public ImmutableArray<AttributeModifier> Modifiers
    {
        get => _modifiers;
        init => _modifiers = ContentArrays.Normalize(value);
    }

    /// <summary>The class's own flat and percent changes to content-defined stats.</summary>
    [Form(Hidden = true)]
    public ImmutableArray<StatModifier> StatModifiers
    {
        get => _statModifiers;
        init => _statModifiers = ContentArrays.Normalize(value);
    }

    /// <summary>The items a new character of this class receives.</summary>
    [Form("Starting items", "The items a new character receives.", Group = "Spawn")]
    public ImmutableArray<ItemStackDefinition> StartingItems
    {
        get => _startingItems;
        init => _startingItems = ContentArrays.Normalize(value);
    }

    /// <summary>The map a new character of this class spawns on.</summary>
    [Form("Start map", "The map a new character of this class appears on.", Group = "Spawn")]
    public required MapId StartMap { get; init; }

    /// <summary>The tile a new character of this class spawns on.</summary>
    [Form("Start", "The tile a new character appears on.", Group = "Spawn")]
    public required TilePosition StartPosition { get; init; }

    /// <summary>The direction a new character of this class faces on spawn.</summary>
    [Form("Start direction", "The direction a new character faces on spawn.", Group = "Spawn")]
    public required Direction StartDirection { get; init; }

    /// <summary>
    /// The looks this class offers to a new character, in authored order.
    /// </summary>
    /// <remarks>
    /// An empty list keeps the legacy single-sprite avatar from <see cref="Sprite"/>. When a look is
    /// offered, <see cref="Sprite"/> remains the fallback for saves and clients that cannot resolve it.
    /// </remarks>
    [Form("Looks", "The looks this class offers when creating a character.", Group = "Appearance")]
    public ImmutableArray<LookDefinition> Looks
    {
        get => _looks;
        init => _looks = ContentArrays.Normalize(value);
    }

    /// <summary>Finds an offered look by identity.</summary>
    /// <param name="id">The look identity.</param>
    /// <param name="look">The matching look, or <see langword="null"/> when this class does not offer it.</param>
    /// <returns><see langword="true"/> when the class offers the look.</returns>
    public bool TryGetLook(Guid id, out LookDefinition? look)
    {
        foreach (var candidate in Looks)
        {
            if (candidate.Id.Value == id)
            {
                look = candidate;
                return true;
            }
        }

        look = null;
        return false;
    }
}
