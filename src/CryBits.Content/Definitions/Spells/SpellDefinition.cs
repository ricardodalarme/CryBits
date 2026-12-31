using System.Collections.Immutable;
using System.Text.RegularExpressions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Spells;

/// <summary>Who a spell is aimed at.</summary>
public enum SpellTarget : byte
{
    /// <summary>The caster, or everything in the radius around them.</summary>
    Self = 0,

    /// <summary>A selected character that may be harmed.</summary>
    Enemy = 1,

    /// <summary>A selected player or the caster; with a radius, party members around them.</summary>
    Ally = 2,

    /// <summary>The way the caster faces.</summary>
    Direction = 3,
}

/// <summary>A spell that players and monsters can cast.</summary>
[FormType(
    TextKey = "spell",
    NameHelp = "The name players read in the spell book and on the hotbar.",
    DescriptionHelp = "A sentence that says what the spell does.",
    Groups = ["General", "Targeting", "Cost", "Timing", "Learning", "Effects", "Area", "Projectile", "Presentation"]
)]
[Definition("spell", List = "spells", Title = "Spells")]
public sealed partial record SpellDefinition : Definition<SpellDefinition>
{
    /// <summary>The longest spell key.</summary>
    public const int MaxKeyLength = 64;

    /// <summary>The farthest a spell may reach or spread, in tiles.</summary>
    public const int MaxTiles = 32;

    /// <summary>The stable name used by effects and scripts.</summary>
    [Form(
        "Key",
        "Stable lowercase name used by the learn_spell effect, scripts and saves (e.g. firebolt).",
        Group = "General"
    )]
    public required string Key
    {
        get;
        init
        {
            if (!IsValidKey(value))
            {
                throw new ArgumentException(
                    $"Spell key '{value}' must be 1..{MaxKeyLength} lowercase letters, digits, underscores, or dots.",
                    nameof(Key)
                );
            }

            field = value;
        }
    } = string.Empty;

    /// <summary>The picture on the hotbar and in the spell book.</summary>
    [Form(
        "Icon",
        "The picture in the spell book and on the hotbar.",
        Group = "General",
        Required = true,
        Asset = AssetFamily.Image
    )]
    public AssetId Icon { get; init; } = AssetId.Empty;

    /// <summary>Spells with the same school are listed together in the spell book; empty for none.</summary>
    [Form("School", "Optional group name, such as fire or holy.", Group = "General", Trim = true)]
    public string School { get; init; } = string.Empty;

    /// <summary>Who the spell is aimed at.</summary>
    [Form("Aimed at", "Self, a chosen enemy, a chosen ally, or the direction the caster faces.", Group = "Targeting")]
    public SpellTarget Target { get; init; } = SpellTarget.Enemy;

    /// <summary>How far the target may be, or how far a directed spell reaches.</summary>
    [Form(
        "Range",
        "How far the target may be. Zero centres the area on the caster.",
        Group = "Targeting",
        Min = 0,
        Max = 32,
        Unit = FormUnit.Tiles
    )]
    public int RangeTiles { get; init; } = 1;

    /// <summary>The area around the point of impact; zero hits one target.</summary>
    [Form(
        "Area radius",
        "Zero affects one target; more affects everyone around the point of impact.",
        Group = "Targeting",
        Min = 0,
        Max = 32,
        Unit = FormUnit.Tiles
    )]
    public int RadiusTiles { get; init; }

    /// <summary>The most characters one cast may affect; zero means no limit.</summary>
    [Form("Most targets", "The most characters one cast affects. Zero means no limit.", Group = "Targeting", Min = 0)]
    public int MaxTargets { get; init; }

    /// <summary>Mana spent by a cast.</summary>
    [Form("Mana cost", "Mana spent when the spell goes off.", Group = "Cost", Min = 0)]
    public int ManaCost { get; init; }

    /// <summary>Health spent by a cast; a caster cannot spend their last point.</summary>
    [Form("Health cost", "Health spent when the spell goes off.", Group = "Cost", Min = 0)]
    public int HealthCost { get; init; }

    /// <summary>An item a player spends on each cast.</summary>
    [Form("Item cost", "An item a player spends on each cast.", Group = "Cost")]
    public ContentId<ItemDefinition>? CostItem { get; init; }

    /// <summary>How many of <see cref="CostItem"/> a cast spends.</summary>
    [Form("Item cost amount", "How many of the item one cast spends.", Group = "Cost", Min = 0)]
    public int CostItemCount { get; init; }

    /// <summary>How long the caster prepares, in ticks; zero casts at once.</summary>
    [Form(
        "Cast time",
        "Preparation before the spell goes off. Zero casts at once.",
        Group = "Timing",
        Min = 0,
        Unit = FormUnit.Ticks
    )]
    public int CastTicks { get; init; }

    /// <summary>How long before the spell can be cast again, in ticks.</summary>
    [Form("Cooldown", "Wait before the spell can be cast again.", Group = "Timing", Min = 0, Unit = FormUnit.Ticks)]
    public int CooldownTicks { get; init; }

    /// <summary>Casting one spell of a group starts the cooldown of all of them; empty for none.</summary>
    [Form(
        "Cooldown group",
        "Casting one spell of a group starts the cooldown of all of them.",
        Group = "Timing",
        Trim = true
    )]
    public string CooldownGroup { get; init; } = string.Empty;

    /// <summary>Whether the caster may walk while preparing; otherwise a step cancels the cast.</summary>
    [Form("Can move while casting", "When off, a step cancels the cast.", Group = "Timing")]
    public bool MoveWhileCasting { get; init; }

    /// <summary>Whether taking damage cancels the cast.</summary>
    [Form("Damage interrupts", "When on, being hurt cancels the cast.", Group = "Timing")]
    public bool InterruptedByDamage { get; init; }

    /// <summary>The level at which a player learns the spell unasked; zero means it must be taught.</summary>
    [Form(
        "Learned at level",
        "Players learn it unasked at this level. Zero means it must be taught by an item or a dialogue.",
        Group = "Learning",
        Min = 0
    )]
    public int LearnAtLevel { get; init; }

    /// <summary>The classes that may learn the spell; empty means every class.</summary>
    [Form("Classes", "The classes that may learn the spell. Empty means every class.", Group = "Learning")]
    public ImmutableArray<ContentId<ClassDefinition>> Classes
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>What happens to each target.</summary>
    [Form("On each target", "What happens to every target.", Group = "Effects")]
    public ImmutableArray<Effect> Effects
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>What happens to the caster.</summary>
    [Form("On the caster", "What happens to the caster, such as a dash.", Group = "Effects")]
    public ImmutableArray<Effect> CasterEffects
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>
    /// An area left on the ground when the spell goes off, or <see langword="null"/> for a spell that
    /// applies its effects at once.
    /// </summary>
    [Form(
        "Leaves an area",
        "The area left on the ground after the spell goes off; leave empty to apply the effects once.",
        Group = "Area"
    )]
    public ContentId<AreaDefinition>? Area { get; init; }

    /// <summary>What the caster needs to cast.</summary>
    [Form("Casting requires", "What the caster needs before casting.", Group = "Effects")]
    public ImmutableArray<Condition> Conditions
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>How far a projectile travels each tick, in world units; zero hits at once.</summary>
    [Form(
        "Projectile speed",
        "How fast it travels. Zero hits at once.",
        Group = "Projectile",
        Min = 0,
        Unit = FormUnit.Speed
    )]
    public int ProjectileSpeed { get; init; }

    /// <summary>How many further characters a projectile passes through.</summary>
    [Form("Pierces", "How many further characters the projectile passes through.", Group = "Projectile", Min = 0)]
    public int ProjectilePierce { get; init; }

    /// <summary>Whether a projectile follows its target.</summary>
    [Form("Follows the target", "When on, the projectile turns towards its target.", Group = "Projectile")]
    public bool ProjectileHoming { get; init; }

    /// <summary>The picture of the projectile.</summary>
    [Form("Projectile picture", "The picture drawn in flight.", Group = "Projectile", Asset = AssetFamily.Image)]
    public AssetId ProjectileSprite { get; init; } = AssetId.Empty;

    /// <summary>The sound of a cast.</summary>
    [Form("Cast sound", "The sound of a cast.", Group = "Presentation", Asset = AssetFamily.Audio)]
    public AssetId CastSound { get; init; } = AssetId.Empty;

    /// <summary>The effect on the caster while the spell is being cast.</summary>
    [Form("Effect while casting", "Plays on the caster for as long as the cast takes.", Group = "Presentation")]
    public ContentId<VisualEffectDefinition>? CastingVisual { get; init; }

    /// <summary>The effect on the caster when the spell goes off.</summary>
    [Form("Effect on cast", "Plays on the caster when the spell goes off.", Group = "Presentation")]
    public ContentId<VisualEffectDefinition>? CastVisual { get; init; }

    /// <summary>The effect that trails a projectile.</summary>
    [Form("Effect of the projectile", "Trails the projectile.", Group = "Presentation")]
    public ContentId<VisualEffectDefinition>? ProjectileVisual { get; init; }

    /// <summary>The effect where the spell lands: on whom it hits, or where a projectile ends.</summary>
    [Form("Effect on impact", "Plays on whom the spell hits, or where the projectile ends.", Group = "Presentation")]
    public ContentId<VisualEffectDefinition>? ImpactVisual { get; init; }

    /// <summary>Whether a text is a usable spell key.</summary>
    public static bool IsValidKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && key.Length <= MaxKeyLength && KeyPattern().IsMatch(key);

    [GeneratedRegex(@"^[a-z0-9_]+(\.[a-z0-9_]+)*$")]
    private static partial Regex KeyPattern();
}
