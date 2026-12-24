using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>
/// An item that can be carried, equipped, or consumed.
/// </summary>
public sealed record ItemDefinition : Definition<ItemDefinition>
{
    private readonly ContentId<ClassDefinition>? _requiredClass;
    private readonly long _potionExperience;
    private readonly ImmutableArray<AttributeModifier> _modifiers = [];
    private readonly ImmutableArray<StatModifier> _statModifiers = [];
    private readonly ImmutableArray<DamageResistance> _resistances = [];
    private readonly ImmutableArray<Effect> _effects = [];
    private readonly ImmutableArray<Condition> _useConditions = [];

    /// <summary>The asset used to draw the item icon.</summary>
    public required AssetId Icon { get; init; }

    /// <summary>The broad category of the item.</summary>
    public required ItemKind Kind { get; init; }

    /// <summary>Whether identical items may share one inventory slot.</summary>
    public required bool Stackable { get; init; }

    /// <summary>The maximum stack size when <see cref="Stackable"/> is <see langword="true"/>.</summary>
    public required int MaxStack { get; init; }

    /// <summary>The equipment slot this item occupies, or <see langword="null"/> when it is not equipment.</summary>
    public EquipmentSlot? EquipSlot { get; init; }

    /// <summary>
    /// The content-defined equipment slot this item occupies, or <see langword="null"/> for a built-in
    /// slot or a non-equipment item. It takes precedence over <see cref="EquipSlot"/>.
    /// </summary>
    public ContentId<EquipmentSlotDefinition>? EquipSlotId { get; init; }

    /// <summary>The content category of the item, or <see langword="null"/> when it has none.</summary>
    public ContentId<ItemCategoryDefinition>? Category { get; init; }

    /// <summary>The rarity of the item, or <see langword="null"/> for the game's default rarity.</summary>
    public ContentId<RarityDefinition>? Rarity { get; init; }

    /// <summary>The damage type of the item, or <see langword="null"/> when it deals untyped damage.</summary>
    public ContentId<DamageTypeDefinition>? DamageType { get; init; }

    /// <summary>
    /// The class that may use this item, or <see langword="null"/> when any class may use it.
    /// </summary>
    /// <exception cref="ArgumentException">The value is an empty <see cref="ContentId{T}"/>.</exception>
    public ContentId<ClassDefinition>? RequiredClass
    {
        get => _requiredClass;
        init
        {
            if (value is { IsEmpty: true })
            {
                throw new ArgumentException(
                    "An optional class reference must be null or a non-empty content identity.",
                    nameof(RequiredClass));
            }

            _requiredClass = value;
        }
    }

    /// <summary>The base purchase price in currency units.</summary>
    public required int Price { get; init; }

    /// <summary>
    /// The experience granted when the item is consumed, or zero when consuming it grants none.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long PotionExperience
    {
        get => _potionExperience;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _potionExperience = value;
        }
    }

    /// <summary>The attribute changes the item grants while equipped.</summary>
    public ImmutableArray<AttributeModifier> Modifiers
    {
        get => _modifiers;
        init => _modifiers = ContentArrays.Normalize(value);
    }

    /// <summary>The content-defined stat changes the item grants while equipped.</summary>
    public ImmutableArray<StatModifier> StatModifiers
    {
        get => _statModifiers;
        init => _statModifiers = ContentArrays.Normalize(value);
    }

    /// <summary>How this item reacts to each damage type while worn.</summary>
    public ImmutableArray<DamageResistance> Resistances
    {
        get => _resistances;
        init => _resistances = ContentArrays.Normalize(value);
    }

    /// <summary>The shared effects applied when the item is consumed.</summary>
    public ImmutableArray<Effect> Effects
    {
        get => _effects;
        init => _effects = ContentArrays.Normalize(value);
    }

    /// <summary>Shared conditions that must hold for a character to use this item.</summary>
    public ImmutableArray<Condition> UseConditions
    {
        get => _useConditions;
        init => _useConditions = ContentArrays.Normalize(value);
    }

    /// <summary>
    /// How attacks with the item reach and how fast they are, or <see langword="null"/> to attack with
    /// the game's combat rules. Only an item worn in the weapon slot may set it.
    /// </summary>
    public WeaponProfile? Weapon { get; init; }

    /// <summary>
    /// The look layers the item adds or hides while equipped, or <see langword="null"/> when wearing
    /// it does not change a character's look.
    /// </summary>
    public ItemAppearance? Appearance { get; init; }
}
